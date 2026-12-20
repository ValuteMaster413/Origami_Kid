using System.Collections.Generic;
using UnityEngine;

// A true squash of one doubled triangular pocket. Its two congruent walls
// share the closed spine O-E. The other side O-X stays attached to the body.
// Split only those walls along their exact angle bisectors, then rotate four
// rigid sectors simultaneously. No heuristic search for a different flap
// occurs once the player has selected a pocket.
internal static class PaperPocketSolver
{
    const float Join=PaperTopology.Join;
    internal sealed class Plan
    {
        internal PaperModel Original,Split;
        internal PaperPicker.Hit Hit;
        internal Vector3 Pivot,Axis,Spine,Bisector,Perp,BisectorEnd,BaseTip;
        internal float Alpha,Sign,StartAngle,MinAngle,MaxAngle=180;
        internal Quaternion[] StartRotations;
        internal Quaternion InnerFrame;
        internal PaperCornerFan.Fan ContactState;
        internal PaperCornerFan.Motion Groups;
        internal readonly List<Vector4> Marks=new List<Vector4>();
        
        internal readonly List<int> Outer=new List<int>();
        
    }
    sealed class Patch
    {
        internal HashSet<int> Faces;
        internal List<Vector3> Triangle;
        internal List<Vector2> UV;
        internal Vector3 Offset,Normal;
        internal float Area;
    }
    struct Candidate
    {
        internal Patch Outer,Inner;
        internal Vector3 Pivot,Tip,Base;
        internal float Score;
    }
    static bool Near(Vector3 a,Vector3 b)=>(a-b).sqrMagnitude<=Join*Join;
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    static Patch GetPatch(PaperTopology t,int seed)
    {
        var f=t.Model.Faces[seed];var ids=new HashSet<int>{seed};var queue=new Queue<int>();queue.Enqueue(seed);
        var origin=f.Vertices[0].Position;var n=f.Normal;
        while(queue.Count>0)
        {
            int i=queue.Dequeue();
            foreach(var s in t.Neighbors[i])
            {
                int j=s.Other(i);if(s.Crease||ids.Contains(j))continue;var g=t.Model.Faces[j];
                if(Vector3.Dot(n,g.Normal)<.99999f)continue;
                bool plane=true;foreach(var v in g.Vertices)if(Mathf.Abs(Vector3.Dot(v.Position-origin,n))>Join){plane=false;break;}
                if(plane){ids.Add(j);queue.Enqueue(j);}
            }
        }
        // Build a convex 2D hull in the wall's plane, removing T-junctions.
        // Merge only smooth fragments. A recorded flat crease still
        // separates adjacent walls (important for the second pocket).
        var u=(f.Vertices[1].Position-origin).normalized;
        var vaxis=Vector3.Cross(n,u).normalized;
        var points=new List<Vector2>();float area=0;var offset=Vector3.zero;
        foreach(int i in ids)
        {
            var g=t.Model.Faces[i];area+=g.Area();offset+=g.VisualOffset*g.Area();
            foreach(var v in g.Vertices)
            {
                var d=v.Position-origin;var p=new Vector2(Vector3.Dot(d,u),Vector3.Dot(d,vaxis));
                bool duplicate=false;foreach(var q in points)if((q-p).sqrMagnitude<Join*Join){duplicate=true;break;}
                if(!duplicate)points.Add(p);
            }
        }
        if(points.Count<3||area<1e-8f)return null;
        points.Sort((a,b)=>{int r=a.x.CompareTo(b.x);return r==0?a.y.CompareTo(b.y):r;});
        var lower=new List<Vector2>();var upper=new List<Vector2>();
        foreach(var p in points)PushHull(lower,p);
        for(int i=points.Count-1;i>=0;i--)PushHull(upper,points[i]);
        lower.RemoveAt(lower.Count-1);upper.RemoveAt(upper.Count-1);lower.AddRange(upper);
        if(lower.Count!=3)return null;
        float hullArea=Mathf.Abs(Cross(lower[1]-lower[0],lower[2]-lower[0]))*.5f;
        if(Mathf.Abs(hullArea-area)>Mathf.Max(.00002f,area*.0002f))return null;
        var triangle=new List<Vector3>();foreach(var p in lower)triangle.Add(origin+u*p.x+vaxis*p.y);
        var uv=new List<Vector2>();
        foreach(var p in triangle)
        {
            float best=float.PositiveInfinity;Vector2 material=default;
            foreach(int i in ids)foreach(var v in t.Model.Faces[i].Vertices)
            {
                float d=(v.Position-p).sqrMagnitude;
                if(d<best){best=d;material=v.UV;}
            }
            if(best>Join*Join)return null;
            uv.Add(material);
        }
        return new Patch{Faces=ids,Triangle=triangle,UV=uv,Normal=n,Offset=offset/area,Area=area};
    }
    static void PushHull(List<Vector2> h,Vector2 p)
    {
        while(h.Count>=2)
        {
            var d=h[h.Count-1]-h[h.Count-2];
            if(Cross(d,p-h[h.Count-1])>Join*d.magnitude)break;
            h.RemoveAt(h.Count-1);
        }
        h.Add(p);
    }
    static bool SameOutline(Patch a,Patch b)
    {
        if(Mathf.Abs(Vector3.Dot(a.Normal,b.Normal))<.99999f)return false;
        foreach(var p in a.Triangle)
        {
            bool yes=false;foreach(var q in b.Triangle)if(Near(p,q)){yes=true;break;}
            if(!yes)return false;
        }
        return true;
    }
    static bool Along(PaperTopology.Seam s,Vector3 a,Vector3 b)
    {
        var d=(b-a).normalized;
        if(d.sqrMagnitude<.99f||!s.OnAxis(a,d))return false;
        return PaperTopology.SegmentDistanceSq(s.P,a,b)<=Join*Join&&
            PaperTopology.SegmentDistanceSq(s.Q,a,b)<=Join*Join;
    }
    static bool Shared(PaperTopology t,Patch a,Patch b,Vector3 p,Vector3 q)
    {
        foreach(var s in t.Seams)
            if(((a.Faces.Contains(s.A)&&b.Faces.Contains(s.B))||(a.Faces.Contains(s.B)&&b.Faces.Contains(s.A)))&&Along(s,p,q))return true;
        return false;
    }
    static bool BodyOnAxis(PaperTopology t,Patch a,Patch b,Vector3 p,Vector3 q)
    {
        bool attached=false;var axis=(q-p).normalized;
        foreach(var s in t.Seams)
        {
            bool x=a.Faces.Contains(s.A)||b.Faces.Contains(s.A),y=a.Faces.Contains(s.B)||b.Faces.Contains(s.B);
            if(x==y)continue;
            if(!s.OnAxis(p,axis))return false;
            attached=true;
        }
        return attached;
    }
    // Flat walls can create the two new bisectors when a corner is grabbed.
    internal static List<Plan> Candidates(PaperTopology t,PaperPicker.Hit hit,Vector3 camera)
    {
        var plans=new List<Plan>();
        if(!hit.Valid||hit.Face<0||hit.Face>=t.Model.Faces.Count||t.Model.Faces.Count>128)return plans;
        var outer=GetPatch(t,hit.Face);if(outer==null)return plans;
        var tried=new HashSet<int>(outer.Faces);var candidates=new List<Candidate>();
        for(int i=0;i<t.Model.Faces.Count;i++)
        {
            if(tried.Contains(i))continue;
            var inner=GetPatch(t,i);
            if(inner==null){tried.Add(i);continue;}
            tried.UnionWith(inner.Faces);
            if(!SameOutline(outer,inner)||Vector3.Dot(outer.Normal,inner.Normal)>-.9999f)continue;
            // Do not open a pocket behind the selected outward-facing wall.
            var toward=outer.Normal;
            if(Vector3.Dot(toward,camera-outer.Triangle[0])<0)toward=-toward;
            float depth=Vector3.Dot(outer.Offset-inner.Offset,toward);
            if(depth< -t.Model.LayerSpacing*.15f)continue;
            for(int j=0;j<3;j++)
            for(int k=0;k<3;k++)
            {
                if(j==k)continue;int l=3-j-k;
                var pivot=outer.Triangle[j];var tip=outer.Triangle[k];var baseTip=outer.Triangle[l];
                if(!Shared(t,outer,inner,pivot,tip)||!BodyOnAxis(t,outer,inner,pivot,baseTip))continue;
                float alpha=Vector3.Angle(tip-pivot,baseTip-pivot);
                if(alpha<15f||alpha>150f)continue;
                // Prefer the actual clicked tip, then the shorter stack distance,
                // then right-angle pivots (normal preliminary-base workflow).
                float scale=Mathf.Max(.001f,(tip-pivot).magnitude);
                float score=(tip-hit.Point).sqrMagnitude/(scale*scale)+
                    Mathf.Abs(alpha-90)*.001f+Mathf.Abs(depth)/scale;
                candidates.Add(new Candidate{Outer=outer,Inner=inner,Pivot=pivot,Tip=tip,Base=baseTip,Score=score});
            }
        }
        candidates.Sort((a,b)=>a.Score.CompareTo(b.Score));
        foreach(var c in candidates)
        {
            if(plans.Count>=4)break;
            var plan=Build(t,hit,c,camera);
            if(plan!=null)plans.Add(plan);
        }
        return plans;
    }
    static Plan Build(PaperTopology t,PaperPicker.Hit hit,Candidate c,Vector3 camera)
    {
        var p=new Plan{Original=t.Model,Hit=hit,Pivot=c.Pivot,Axis=(c.Base-c.Pivot).normalized,Spine=(c.Tip-c.Pivot).normalized};
        p.Alpha=Vector3.Angle(p.Axis,p.Spine);
        p.BaseTip=c.Base;
        float lenX=(c.Base-c.Pivot).magnitude,lenE=(c.Tip-c.Pivot).magnitude;
        p.BisectorEnd=(c.Tip*lenX+c.Base*lenE)/(lenX+lenE);
        p.Bisector=(p.Axis+p.Spine).normalized;
        p.Perp=Vector3.ProjectOnPlane(p.Spine,p.Axis).normalized;
        if(!PaperCornerFan.Frame(p.Bisector,p.Spine,out p.InnerFrame))return null;
        var cut=Vector3.ProjectOnPlane(p.Spine,p.Bisector).normalized;
        var raw=new List<PaperModel.Face>();var groups=new List<int>();
        for(int i=0;i<t.Model.Faces.Count;i++)
        {
            var f=t.Model.Faces[i];
            bool a=c.Outer.Faces.Contains(i),b=c.Inner.Faces.Contains(i);
            if(!a&&!b){raw.Add(f);groups.Add(0);continue;}
            FoldSolver.Split(f,p.Pivot,cut,out var pos,out var neg);
            if(pos!=null){if(a)p.Outer.Add(raw.Count);raw.Add(pos);groups.Add(a?2:1);}
            if(neg!=null){if(a)p.Outer.Add(raw.Count);raw.Add(neg);groups.Add(a?3:0);}
        }
        if(!groups.Contains(1)||!groups.Contains(2)||!groups.Contains(3)||!groups.Contains(0))return null;
        p.Split=new PaperModel(raw,t.Model.LayerSpacing);
        var topo=new PaperTopology(p.Split,null);
        p.ContactState=new PaperCornerFan.Fan{Source=p.Split,Pivot=p.Pivot,Seams=topo.Seams};
        p.Groups=new PaperCornerFan.Motion{Group=groups.ToArray(),Count=4,Root=0};
        PaperCornerFan.CacheContacts(p.ContactState);
        foreach(var s in topo.Seams)
            if(groups[s.A]!=groups[s.B])PaperCreases.Add(p.Marks,s.U,s.V);
        // Prefer unfolding away from the adjacent inner wall. Reflection
        // of the entire setup automatically reverses the signed angle.
        var lift=Vector3.Cross(p.Axis,p.Perp);
        float h=Vector3.Dot(lift,c.Outer.Offset-c.Inner.Offset);
        if(Mathf.Abs(h)<PaperModel.Epsilon)h=Vector3.Dot(lift,camera-p.Pivot);
        p.Sign=h>=0?1:-1;
        p.StartAngle=0;
        if(!Prepare(p))
        {
            p.Sign=-p.Sign;
            if(!Prepare(p))return null;
        }
        return p;
    }
    // With theta = alpha/2 and phi the outer-wall rotation:
    // the moving spine lies in the angular midplane, and satisfies
    // dot(spine,bisectorA)=dot(spine,bisectorB)=cos(theta).
    static bool Rotations(Plan p,float angle,out Quaternion[] q)
    {
        q=new[]{Quaternion.identity,Quaternion.identity,Quaternion.identity,Quaternion.identity};
        if(angle<=0)return true;
        float phi=p.Sign*angle;
        q[3]=Quaternion.AngleAxis(phi,p.Axis);
        var s2=q[3]*p.Bisector;
        float k=Mathf.Tan(p.Alpha*.5f*Mathf.Deg2Rad)*Mathf.Cos(angle*.5f*Mathf.Deg2Rad);
        if(angle>=180)k=0;
        var mid=Quaternion.AngleAxis(phi*.5f,p.Axis)*p.Perp;
        var e=((1-k*k)*p.Axis+2*k*mid)/(1+k*k);
        if(!PaperCornerFan.Frame(p.Bisector,e,out var f1)||!PaperCornerFan.Frame(s2,e,out var f2))return false;
        q[1]=f1*Quaternion.Inverse(p.InnerFrame);q[2]=f2*Quaternion.Inverse(p.InnerFrame);
        return true;
    }
    static bool Relative(Plan p,float angle,out Quaternion[] q)
    {
        if(!Rotations(p,angle,out q))return false;
        for(int i=0;i<q.Length;i++)q[i]=q[i]*Quaternion.Inverse(p.StartRotations[i]);
        return true;
    }
    static bool CheckedPose(Plan p,float angle,bool first,out PaperModel result)
    {
        result=p.Split;
        if(Mathf.Abs(angle-p.StartAngle)<.0001f)return true;
        if(!Relative(p,angle,out var q))return false;
        var faces=PaperCornerFan.Pose(p.ContactState,p.Groups,q);
        if(!PaperCornerFan.Clear(p.ContactState,p.Groups,q,faces,first))return false;
        foreach(var s in p.ContactState.Seams)
        {
            var a=q[p.Groups.Group[s.A]];var b=q[p.Groups.Group[s.B]];
            if((PaperCornerFan.Position(p.ContactState,a,s.P)-PaperCornerFan.Position(p.ContactState,b,s.R)).sqrMagnitude>1e-8f||
               (PaperCornerFan.Position(p.ContactState,a,s.Q)-PaperCornerFan.Position(p.ContactState,b,s.S)).sqrMagnitude>1e-8f)return false;
        }
        if(angle>=179.999f||angle<=.001f)
        {
            float near=Mathf.MoveTowards(angle,p.StartAngle,1f);
            if(!Relative(p,near,out var before)||!PaperCornerFan.Space(p.ContactState,p.Groups,faces,q,before))return false;
        }
        var candidate=new PaperModel(faces,p.Split.LayerSpacing);
        if(Mathf.Abs(candidate.Area()-p.Original.Area())>Mathf.Max(.00002f,p.Original.Area()*.0001f))return false;
        result=candidate;return true;
    }
    static float Sweep(Plan p,float end)
    {
        float angle=p.StartAngle;
        int n=Mathf.CeilToInt(Mathf.Abs(end-angle)/2f);
        for(int i=0;i<n;i++)
        {
            float a=Mathf.MoveTowards(angle,end,2f);
            if(!CheckedPose(p,a,i==0,out _))
            {
                // Refine from the safe side instead of jumping to another
                // mechanism or cancelling the entire gesture.
                float lo=angle,hi=a;
                for(int k=0;k<4;k++)
                {
                    float mid=(lo+hi)*.5f;
                    if(CheckedPose(p,mid,i==0,out _))lo=mid;else hi=mid;
                }
                return lo;
            }
            angle=a;
        }
        return angle;
    }
    static bool Prepare(Plan p)
    {
        if(!Rotations(p,p.StartAngle,out p.StartRotations))return false;
        p.MinAngle=Sweep(p,0);p.MaxAngle=Sweep(p,180);
        return p.MaxAngle-p.MinAngle>2f;
    }
    internal static bool TryAngle(Plan p,float angle,out PaperModel result)
        =>TryAngle(p,angle,out result,out _);
    internal static bool TryAngle(Plan p,float angle,out PaperModel result,out float actual)
    {
        actual=Mathf.Clamp(angle,p.MinAngle,p.MaxAngle);
        return CheckedPose(p,actual,Mathf.Abs(actual-p.StartAngle)<2f,out result);
    }

    // Reconstruct the four sectors of a real, already creased pocket from
    // material topology, even if its walls are tilted or it was folded
    // before some other operation. Never restore an unrelated old snapshot.
    sealed class Sector
    {
        internal Patch Patch;
        internal Vector2 U,V;
        internal Vector3 P,A,B;
        internal float Angle;
    }
    static bool At(Patch p,Vector2 apex,out Sector s)
    {
        s=null;int k=-1;
        for(int i=0;i<3;i++)if((p.UV[i]-apex).sqrMagnitude<=1e-9f){k=i;break;}
        if(k<0)return false;
        int a=(k+1)%3,b=(k+2)%3;
        var u=p.UV[a]-apex;var v=p.UV[b]-apex;
        if(Cross(u,v)<0){int tmp=a;a=b;b=tmp;var w=u;u=v;v=w;}
        if(u.sqrMagnitude<1e-10f||v.sqrMagnitude<1e-10f)return false;
        var origin=p.Triangle[k];
        var x=(p.Triangle[a]-origin).normalized;var y=(p.Triangle[b]-origin).normalized;
        float angle=Vector3.Angle(x,y);
        if(angle<7.5f||angle>75f)return false;
        s=new Sector{Patch=p,U=u.normalized,V=v.normalized,P=origin,A=x,B=y,Angle=angle};
        return true;
    }
    static bool Linked(PaperTopology t,Sector a,Sector b)
    {
        if(Vector2.Dot(a.V,b.U)<.99999f||Vector3.Dot(a.B,b.A)<.99999f||
            !Near(a.P,b.P))return false;
        foreach(var seam in t.Seams)
            if(((a.Patch.Faces.Contains(seam.A)&&b.Patch.Faces.Contains(seam.B))||
                (a.Patch.Faces.Contains(seam.B)&&b.Patch.Faces.Contains(seam.A)))&&
                seam.OnAxis(a.P,a.B))return true;
        return false;
    }
    static Sector Reverse(Sector s)=>new Sector{Patch=s.Patch,U=s.V,V=s.U,P=s.P,A=s.B,B=s.A,Angle=s.Angle};
    sealed class Existing
    {
        internal Sector[] S;
        internal float Score;
    }
    static bool Attached(PaperTopology t,HashSet<int> pocket,Vector3 pivot,Vector3 axis)
    {
        bool attached=false;
        foreach(var s in t.Seams)
        {
            if(pocket.Contains(s.A)==pocket.Contains(s.B))continue;
            if(!s.OnAxis(pivot,axis))return false;
            attached=true;
        }
        return attached;
    }
    static Plan BuildExisting(PaperTopology t,PaperPicker.Hit hit,Sector[] s,Vector3 camera)
    {
        var p=new Plan{Original=t.Model,Split=t.Model,Hit=hit,Pivot=s[0].P,Axis=s[0].A,
            Bisector=s[0].B,Alpha=2*s[0].Angle};
        p.Perp=Vector3.ProjectOnPlane(p.Bisector,p.Axis).normalized;
        if(p.Perp.sqrMagnitude<.99f)return null;
        p.Spine=Quaternion.AngleAxis(p.Alpha,Vector3.Cross(p.Axis,p.Perp).normalized)*p.Axis;
        if(!PaperCornerFan.Frame(p.Bisector,p.Spine,out p.InnerFrame))return null;
        // The two outside base rays are the same spatial hinge, while the
        // four actual material sectors keep their separate identities.
        var selected=new HashSet<int>();var groups=new int[t.Model.Faces.Count];
        for(int i=0;i<4;i++)foreach(int f in s[i].Patch.Faces)
        {if(!selected.Add(f))return null;groups[f]=i;}
        if(!Attached(t,selected,p.Pivot,p.Axis))return null;
        p.ContactState=new PaperCornerFan.Fan{Source=p.Split,Pivot=p.Pivot,Seams=t.Seams};
        p.Groups=new PaperCornerFan.Motion{Group=groups,Count=4,Root=0};
        PaperCornerFan.CacheContacts(p.ContactState);
        var other=s[3].A; // second bisector; outside ray is s[3].B
        float signed=Vector3.SignedAngle(Vector3.ProjectOnPlane(p.Bisector,p.Axis),
            Vector3.ProjectOnPlane(other,p.Axis),p.Axis);
        p.StartAngle=Mathf.Abs(signed);p.Sign=signed>=0?1:-1;
        // Flat endpoints have ambiguous signed angle. Test both sides, but
        // never change the chosen side during a gesture.
        bool flat=p.StartAngle<.1f||p.StartAngle>179.9f;
        if(p.StartAngle<.1f)p.StartAngle=0;
        if(p.StartAngle>179.9f)p.StartAngle=180;
        Plan best=null;float bestRange=0;
        for(int attempt=0;attempt<(flat?2:1);attempt++)
        {
            if(attempt==1)p.Sign=-p.Sign;
            if(!Rotations(p,p.StartAngle,out var q))continue;
            // Do not mistake a different spherical branch for a pocket.
            if((q[1]*p.Spine-s[1].B).magnitude>.0005f||
                (q[2]*p.Spine-s[2].A).magnitude>.0005f||
                (q[3]*p.Bisector-other).magnitude>.0005f)continue;
            if(!Prepare(p))continue;
            float range=p.MaxAngle-p.MinAngle;
            if(range>bestRange)
            {
                bestRange=range;
                best=new Plan{Original=p.Original,Split=p.Split,Hit=p.Hit,Pivot=p.Pivot,
                    Axis=p.Axis,Spine=p.Spine,Bisector=p.Bisector,Perp=p.Perp,Alpha=p.Alpha,
                    Sign=p.Sign,StartAngle=p.StartAngle,StartRotations=p.StartRotations,
                    MinAngle=p.MinAngle,MaxAngle=p.MaxAngle,InnerFrame=p.InnerFrame,
                    ContactState=p.ContactState,Groups=p.Groups};
            }
            if(range>=179.9f)break;
        }
        return best;
    }
    static void AddChain(PaperTopology t,PaperPicker.Hit hit,Sector[] s,List<Existing> found)
    {
        if(Vector3.Dot(s[0].A,s[3].B)<.99999f)return;
        for(int i=1;i<4;i++)if(Mathf.Abs(s[i].Angle-s[0].Angle)>.05f)return;
        int group=-1;var seen=new HashSet<int>();
        for(int i=0;i<4;i++)foreach(int f in s[i].Patch.Faces)
        {if(!seen.Add(f))return;if(f==hit.Face)group=i;}
        // The grabbed wall should move; never silently grab a distant wall.
        if(group<=0)return;
        if(!Attached(t,seen,s[0].P,s[0].A))return;
        float score=(group>=2?0:1)+(1-Vector3.Dot(s[0].A,s[3].B))*1000;
        found.Add(new Existing{S=s,Score=score});
    }
    internal static Plan Resume(PaperTopology t,PaperPicker.Hit hit,Vector3 camera)
    {
        if(!hit.Valid||hit.Face<0||hit.Face>=t.Model.Faces.Count||t.Model.Faces.Count>128)return null;
        var clicked=GetPatch(t,hit.Face);if(clicked==null)return null;
        var patches=new List<Patch>{clicked};var visited=new HashSet<int>(clicked.Faces);
        for(int i=0;i<t.Model.Faces.Count;i++)
        {
            if(visited.Contains(i))continue;
            var p=GetPatch(t,i);
            if(p==null){visited.Add(i);continue;}
            visited.UnionWith(p.Faces);patches.Add(p);
        }
        var found=new List<Existing>();
        // Try the material vertices of the clicked triangular sector, not
        // unrelated corners that happen to be close in screen pixels.
        foreach(var apex in clicked.UV)
        {
            var sectors=new List<Sector>();foreach(var patch in patches)
                if(At(patch,apex,out var sec))sectors.Add(sec);
            if(sectors.Count<4||sectors.Count>16)continue;
            foreach(var a in sectors)foreach(var b in sectors)
            {
                if(a==b||!Linked(t,a,b))continue;
                foreach(var c in sectors)
                {
                    if(c==a||c==b||!Linked(t,b,c))continue;
                    foreach(var d in sectors)
                    {
                        if(d==a||d==b||d==c||!Linked(t,c,d))continue;
                        AddChain(t,hit,new[]{a,b,c,d},found);
                        AddChain(t,hit,new[]{Reverse(d),Reverse(c),Reverse(b),Reverse(a)},found);
                    }
                }
            }
        }
        found.Sort((a,b)=>a.Score.CompareTo(b.Score));
        Plan best=null;float range=0;int attempts=0;
        foreach(var candidate in found)
        {
            if(attempts++>=12)break;
            var p=BuildExisting(t,hit,candidate.S,camera);
            if(p==null)continue;
            float r=p.MaxAngle-p.MinAngle;
            if(r>range){best=p;range=r;}
            if(range>=179.9f)break;
        }
        return best;
    }
    internal static Plan Pick(PaperTopology t,PaperPicker.Hit hit,Vector3 camera)
    {
        var existing=Resume(t,hit,camera);
        if(existing!=null)return existing;
        var candidates=Candidates(t,hit,camera);
        // Prefer a complete pocket. A blocked candidate must not consume
        // an otherwise valid simpler crease gesture.
        foreach(var p in candidates)if(p.MaxAngle>=179.9f)return p;
        Plan best=null;foreach(var p in candidates)if(best==null||p.MaxAngle>best.MaxAngle)best=p;
        return best;
    }
}
