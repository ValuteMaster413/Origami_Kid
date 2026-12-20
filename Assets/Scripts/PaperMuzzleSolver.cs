using System.Collections.Generic;
using UnityEngine;

// Ctrl+Alt only. Nested doubled material packets on a common base and
// spine hinge move together, with wall sides defined by layer order.
// Unrelated ears and the body retain their geometry.
internal static class PaperMuzzleSolver
{
    const float Join=PaperTopology.Join;
    internal sealed class Plan
    {
        internal PaperModel Original,Split;
        internal Vector3 Pivot,Axis,Spine,Perp,Bisector;
        internal Quaternion Frame;
        internal float Alpha,TargetA,TargetB,MaxAngle,Score;
        internal int PacketCount;
        internal PaperCornerFan.Fan ContactState;
        internal PaperCornerFan.Motion Groups;
        internal readonly List<Vector4> Marks=new List<Vector4>();
        internal bool IsMoving(int face)=>face>=0&&face<Groups.Group.Length&&Groups.Group[face]!=0;
    }
    sealed class Candidate
    {
        internal HashSet<int> Moving,WallA;
        internal int PacketCount=1;
        internal Vector3 Pivot,Axis,Spine;
        internal float Score;
    }

    static bool Intersection(Vector3 p,Vector3 u,Vector3 q,Vector3 v,out Vector3 point)
    {
        point=p;float d=Vector3.Dot(u,v),det=1-d*d;
        if(det<.015f)return false;
        Vector3 diff=q-p;
        float a=(Vector3.Dot(diff,u)-d*Vector3.Dot(diff,v))/det;
        float b=(d*Vector3.Dot(diff,u)-Vector3.Dot(diff,v))/det;
        point=p+a*u;
        return (point-(q+b*v)).sqrMagnitude<Join*Join*4;
    }
    static bool Planar(PaperModel.Face face,Vector3 p,Vector3 normal)
    {
        if(Mathf.Abs(Vector3.Dot(face.Normal,normal))<.99999f)return false;
        foreach(var v in face.Vertices)
            if(Mathf.Abs(Vector3.Dot(v.Position-p,normal))>Join)return false;
        return true;
    }
    static bool SameLine(Vector3 p,Vector3 a,Vector3 q,Vector3 b)
        => Mathf.Abs(Vector3.Dot(a,b))>.99999f&&Vector3.Cross(q-p,a).sqrMagnitude<Join*Join*4;
    static float Area(PaperTopology t,HashSet<int> set)
    {
        float a=0;foreach(int i in set)a+=t.Model.Faces[i].Area();return a;
    }

    // Reconstruct from the actual current material topology, including
    // hidden centre layers at the exact same spatial corner as an ear.
    internal static Plan Build(PaperTopology t,PaperPicker.Hit hit,Vector3 camera,float paperSize)
        =>Build(t,hit,camera,paperSize,out _);

    internal static Plan Build(PaperTopology t,PaperPicker.Hit hit,Vector3 camera,float paperSize,out string reason)
    {
        reason="Select the centre tip.";
        if(!hit.Valid||hit.Face<0||hit.Face>=t.Model.Faces.Count||t.Model.Faces.Count>128)return null;
        float tolerance=Mathf.Max(Join*6,paperSize*.022f);
        var choices=new List<Candidate>();
        int spines=0,localComponents=0;
        foreach(var s in t.Seams)
        {
            var a=t.Model.Faces[s.A];var b=t.Model.Faces[s.B];
            if(Vector3.Dot(a.Normal,b.Normal)>-.9999f||!Planar(b,s.P,a.Normal))continue;
            var spineAxis=(s.Q-s.P).normalized;
            if(spineAxis.sqrMagnitude<.99f)continue;
            if(PaperTopology.SegmentDistanceSq(hit.Point,s.P,s.Q)>tolerance*tolerance)continue;
            spines++;
            var checkedAxes=new List<PaperTopology.Seam>();
            foreach(var baseSeam in t.Seams)
            {
                if(!baseSeam.Crease||!Planar(t.Model.Faces[baseSeam.A],s.P,a.Normal)&&
                   !Planar(t.Model.Faces[baseSeam.B],s.P,a.Normal))continue;
                var axis=(baseSeam.Q-baseSeam.P).normalized;
                if(axis.sqrMagnitude<.99f)continue;
                if(!Intersection(s.P,spineAxis,baseSeam.P,axis,out var pivot))continue;
                if(PaperTopology.SegmentDistanceSq(pivot,baseSeam.P,baseSeam.Q)>Join*Join*9)continue;
                float length=Vector3.Dot(hit.Point-pivot,spineAxis);
                if(Mathf.Abs(length)<tolerance*1.5f||Vector3.Cross(hit.Point-pivot,spineAxis).magnitude>tolerance)continue;
                var spine=length>=0?spineAxis:-spineAxis;
                if(Mathf.Max(Vector3.Dot(s.P-pivot,spine),Vector3.Dot(s.Q-pivot,spine))<Join)continue;
                bool duplicate=false;foreach(var old in checkedAxes)
                    if(old.OnAxis(pivot,axis)){duplicate=true;break;}
                if(duplicate)continue;
                var moving=PaperHingeSolver.Component(t,s.A,pivot,axis);
                if(!moving.Contains(s.B)||moving.Count==t.Model.Faces.Count||
                   moving.Contains(baseSeam.A)==moving.Contains(baseSeam.B))continue;
                checkedAxes.Add(baseSeam);
                localComponents++;
                var baseDirection=(baseSeam.P-pivot).sqrMagnitude>(baseSeam.Q-pivot).sqrMagnitude?
                    baseSeam.P-pivot:baseSeam.Q-pivot;
                if(Vector3.Dot(baseDirection,axis)<0)axis=-axis;
                float alpha=Vector3.Angle(axis,spine);
                if(alpha<12f||alpha>168f)continue;
                float aa=0,bb=0;bool valid=true,tipA=false,tipB=false;
                foreach(int i in moving)
                {
                    var f=t.Model.Faces[i];
                    if(!Planar(f,pivot,a.Normal)){valid=false;break;}
                    bool first=Vector3.Dot(f.Normal,a.Normal)>0;
                    if(first)aa+=f.Area();else bb+=f.Area();
                    foreach(var vertex in f.Vertices)
                        if((vertex.Position-hit.Point).sqrMagnitude<=tolerance*tolerance)
                        {if(first)tipA=true;else tipB=true;}
                }
                if(!valid||!tipA||!tipB||aa<1e-7f||bb<1e-7f||aa+bb>t.Model.Area()*.67f||
                   Mathf.Abs(aa-bb)>Mathf.Max(aa,bb)*.12f)continue;
                // Two local walls must share ONE spine, not a series of
                // other creases which would move unrelated ears or body.
                foreach(var seam in t.Seams)
                {
                    bool x=moving.Contains(seam.A),y=moving.Contains(seam.B);
                    if(x!=y&&!seam.OnAxis(pivot,axis)){valid=false;break;}
                    if(x&&y&&Vector3.Dot(t.Model.Faces[seam.A].Normal,t.Model.Faces[seam.B].Normal)<0&&
                       !seam.OnAxis(pivot,spine)){valid=false;break;}
                }
                if(!valid)continue;
                // The component must have a genuine base hinge at both walls.
                bool baseA=false,baseB=false;
                foreach(var seam in t.Seams)
                {
                    if(moving.Contains(seam.A)==moving.Contains(seam.B)||!seam.OnAxis(pivot,axis))continue;
                    int i=moving.Contains(seam.A)?seam.A:seam.B;
                    if(Vector3.Dot(a.Normal,t.Model.Faces[i].Normal)>0)baseA=true;else baseB=true;
                }
                if(!baseA||!baseB)continue;
                float score=PaperTopology.SegmentDistanceSq(hit.Point,s.P,s.Q)/Mathf.Max(tolerance*tolerance,1e-9f)
                    +(moving.Contains(hit.Face)?0f:.15f)+Mathf.Abs(aa-bb)/(aa+bb)
                    +(a.VisualOffset-b.VisualOffset).magnitude/Mathf.Max(t.Model.LayerSpacing,Join)*.04f
                    +(aa+bb)/t.Model.Area()*.35f;
                bool same=false;
                foreach(var old in choices)
                    if(old.Moving.SetEquals(moving)&&SameLine(old.Pivot,old.Axis,pivot,axis)&&
                       Vector3.Dot(old.Spine,spine)>.9999f){same=true;break;}
                if(!same)
                {
                    var wallA=new HashSet<int>();
                    foreach(int i in moving)
                        if(Vector3.Dot(t.Model.Faces[i].Normal,a.Normal)>0)wallA.Add(i);
                    choices.Add(new Candidate{Moving=moving,WallA=wallA,Pivot=pivot,
                        Axis=axis,Spine=spine,Score=score});
                }
            }
        }
        // The middle flap can contain another closed flap on exactly
        // the same base AND spine. It is not a stationary obstruction.
        // Merge complete nested material packets BEFORE trying trajectories.
        // Never retry only one packet after discovering nested paper.
        choices=MergeNested(t,choices);
        choices.Sort((x,y)=>x.Score.CompareTo(y.Score));
        Plan best=null;float rank=float.NegativeInfinity;int tried=0;
        foreach(var choice in choices)
        {
            if(tried++>=8)break;
            var plan=BuildPlan(t,choice,camera);
            if(plan==null)continue;
            // Prefer a complete inward fold, then the actual material under
            // the cursor. A blocked candidate cannot silently move an ear.
            float strength=Mathf.Abs(plan.TargetA-plan.TargetB)*plan.MaxAngle/180f;
            float quality=strength-choice.Score*25f;
            if(quality>rank){rank=quality;best=plan;}
            if(strength>179.5f&&choice.Score<.5f)break;
        }
        if(best!=null)reason="Middle nested flap found.";
        else if(spines==0)reason="No closed spine at the grabbed tip. Grab the centre double flap.";
        else if(localComponents==0)reason="The double flap has no independent base hinge here.";
        else if(choices.Count==0)reason="The middle packet is connected to other faces off its base.";
        else reason="The double flap is blocked by nearby paper. Open one ear fully first.";
        return best;
    }

    // Each elementary material packet consists of two opposite-facing
    // walls. Their *normal* distinguishes walls inside that one packet,
    // but does not tell which side of a nested stack they belong to.
    static void WallHeights(PaperTopology t,Candidate c,Vector3 n,
        out float ha,out float hb)
    {
        ha=hb=0;float aa=0,ab=0;
        foreach(int i in c.Moving)
        {
            var f=t.Model.Faces[i];float area=f.Area();
            float h=Vector3.Dot(f.VisualOffset,n)*area;
            if(c.WallA.Contains(i)){ha+=h;aa+=area;}
            else {hb+=h;ab+=area;}
        }
        ha/=Mathf.Max(aa,1e-10f);hb/=Mathf.Max(ab,1e-10f);
    }

    static bool ContainsPoint(PaperModel.Face face,Vector3 point)
    {
        var n=face.Normal;var v=face.Vertices;
        if(Mathf.Abs(Vector3.Dot(point-v[0].Position,n))>Join*2)return false;
        for(int i=0;i<v.Count;i++)
        {
            var a=v[i].Position;var b=v[(i+1)%v.Count].Position;
            if(Vector3.Dot(Vector3.Cross((b-a).normalized,point-a),n)<-Join*2)return false;
        }
        return true;
    }

    static bool Covers(PaperTopology t,Candidate a,Candidate b)
    {
        // Test the footprint, not just apparent screen proximity.
        // Includes fragmented faces; all vertices of either packet must
        // be covered by the other. Area guards against unrelated flaps.
        float aa=Area(t,a.Moving),ab=Area(t,b.Moving);
        if(Mathf.Abs(aa-ab)>Mathf.Max(aa,ab)*.002f)return false;
        foreach(int i in a.Moving)
            foreach(var v in t.Model.Faces[i].Vertices)
            {
                bool found=false;
                foreach(int j in b.Moving)
                    if(ContainsPoint(t.Model.Faces[j],v.Position)){found=true;break;}
                if(!found)return false;
            }
        return true;
    }

    static bool Nested(PaperTopology t,Candidate a,Candidate b)
    {
        if(a.Moving.Overlaps(b.Moving)||
            (a.Pivot-b.Pivot).sqrMagnitude>Join*Join*4||
            Vector3.Dot(a.Axis,b.Axis)<.99999f||
            Vector3.Dot(a.Spine,b.Spine)<.99999f||
            !SameLine(a.Pivot,a.Axis,b.Pivot,b.Axis))return false;
        var n=Vector3.Cross(a.Axis,a.Spine).normalized;
        WallHeights(t,a,n,out float a1,out float a2);
        WallHeights(t,b,n,out float b1,out float b2);
        float loA=Mathf.Min(a1,a2),hiA=Mathf.Max(a1,a2);
        float loB=Mathf.Min(b1,b2),hiB=Mathf.Max(b1,b2);
        // Only include another packet whose two walls are sandwiched
        // inside this pair (or which encloses this pair). A nearby ear
        // that is merely stacked outside must stay independent.
        float eps=Mathf.Max(PaperModel.Epsilon,t.Model.LayerSpacing*.12f);
        bool nested=loA<loB-eps&&hiA>hiB+eps||loB<loA-eps&&hiB>hiA+eps;
        return nested&&Covers(t,a,b)&&Covers(t,b,a);
    }

    static List<Candidate> MergeNested(PaperTopology t,List<Candidate> input)
    {
        var result=new List<Candidate>();
        var used=new bool[input.Count];
        for(int i=0;i<input.Count;i++)
        {
            if(used[i])continue;
            var ids=new List<int>{i};used[i]=true;
            for(int k=0;k<ids.Count;k++)
                for(int j=0;j<input.Count;j++)
                    if(!used[j]&&Nested(t,input[ids[k]],input[j]))
                    {used[j]=true;ids.Add(j);}
            var seed=input[i];
            if(ids.Count==1){result.Add(seed);continue;}
            var merged=new Candidate{Moving=new HashSet<int>(),WallA=new HashSet<int>(),
                Pivot=seed.Pivot,Axis=seed.Axis,Spine=seed.Spine,
                Score=seed.Score,PacketCount=ids.Count};
            Vector3 n=Vector3.Cross(seed.Axis,seed.Spine).normalized;
            foreach(int id in ids)
            {
                var packet=input[id];
                WallHeights(t,packet,n,out float ha,out float hb);
                bool firstPositive=ha>hb;
                merged.Moving.UnionWith(packet.Moving);
                foreach(int f in packet.Moving)
                    if(packet.WallA.Contains(f)==firstPositive)merged.WallA.Add(f);
                merged.Score=Mathf.Min(merged.Score,packet.Score);
            }
            result.Add(merged);
        }
        return result;
    }

    static void FindGap(PaperTopology t,Candidate c,Plan p,float heightA,float heightB,
        out float low,out float high)
    {
        low=-180;high=180;
        var normal=Vector3.Cross(p.Axis,p.Perp).normalized;
        float pocketArea=Area(t,c.Moving)*.5f;
        var done=new HashSet<int>(c.Moving);
        var components=new List<HashSet<int>>();
        for(int i=0;i<t.Model.Faces.Count;i++)
        {
            if(done.Contains(i))continue;
            var comp=PaperHingeSolver.Component(t,i,p.Pivot,p.Axis);
            done.UnionWith(comp);components.Add(comp);
        }
        int body=-1;float biggest=0;
        for(int i=0;i<components.Count;i++)
        {
            float area=Area(t,components[i]);
            if(area>biggest){biggest=area;body=i;}
        }
        for(int i=0;i<components.Count;i++)
        {
            if(i==body)continue;
            var comp=components[i];
            float area=Area(t,comp);
            if(area<pocketArea*.18f||area>pocketArea*2.7f)continue;
            Vector3 center=Vector3.zero,offset=Vector3.zero;
            foreach(int f in comp)
            {
                var face=t.Model.Faces[f];float w=face.Area();
                center+=PaperTopology.Center(face)*w;offset+=face.VisualOffset*w;
            }
            center/=area;offset/=area;
            var radial=Vector3.ProjectOnPlane(center-p.Pivot,p.Axis);
            if(radial.magnitude<Join*4)continue;
            float angle=Vector3.SignedAngle(p.Perp,radial.normalized,p.Axis);
            if(Mathf.Abs(angle)<.8f)
            {
                // A coincident outer ear blocks precisely its own stack side.
                // This is why the centre can be picked before moving it away.
                float height=Vector3.Dot(offset,normal);
                if(height>=Mathf.Max(heightA,heightB)-Join*.25f)high=0;
                else if(height<=Mathf.Min(heightA,heightB)+Join*.25f)low=0;
            }
            else
            {
                float positive=angle<0?angle+360:angle;
                high=Mathf.Min(high,positive);low=Mathf.Max(low,positive-360);
            }
        }
    }

    static Plan BuildPlan(PaperTopology t,Candidate c,Vector3 camera)
    {
        var p=new Plan{Original=t.Model,Pivot=c.Pivot,Axis=c.Axis,Spine=c.Spine,
            Alpha=Vector3.Angle(c.Axis,c.Spine),Score=c.Score,PacketCount=c.PacketCount};
        p.Perp=Vector3.ProjectOnPlane(p.Spine,p.Axis).normalized;
        p.Bisector=(p.Axis+p.Spine).normalized;
        if(p.Perp.sqrMagnitude<.99f||!PaperCornerFan.Frame(p.Bisector,p.Spine,out p.Frame))return null;
        var cut=Vector3.ProjectOnPlane(p.Spine,p.Bisector).normalized;
        var faces=new List<PaperModel.Face>();var groups=new List<int>();
        var normal=Vector3.Cross(p.Axis,p.Perp).normalized;
        float heightA=0,heightB=0,areaA=0,areaB=0;
        for(int i=0;i<t.Model.Faces.Count;i++)
        {
            var f=t.Model.Faces[i];
            if(!c.Moving.Contains(i)){faces.Add(f);groups.Add(0);continue;}
            bool a=c.WallA.Contains(i);
            float area=f.Area();
            if(a){areaA+=area;heightA+=Vector3.Dot(f.VisualOffset,normal)*area;}
            else {areaB+=area;heightB+=Vector3.Dot(f.VisualOffset,normal)*area;}
            FoldSolver.Split(f,p.Pivot,cut,out var pos,out var neg);
            if(pos!=null){faces.Add(pos);groups.Add(a?1:3);}
            if(neg!=null){faces.Add(neg);groups.Add(a?2:4);}
        }
        if(!groups.Contains(0)||!groups.Contains(1)||!groups.Contains(2)||!groups.Contains(3)||!groups.Contains(4))return null;
        heightA/=areaA;heightB/=areaB;
        p.Split=new PaperModel(faces,t.Model.LayerSpacing);
        var topo=new PaperTopology(p.Split,null);
        // Certify exactly the five designed rigid groups. There cannot be
        // another off-axis attachment to a stationary ear.
        foreach(var seam in topo.Seams)
        {
            int a=groups[seam.A],b=groups[seam.B];
            if(a==b)continue;
            if(a>b){int tmp=a;a=b;b=tmp;}
            Vector3 hinge;
            if(a==0&&(b==2||b==4))hinge=p.Axis;
            else if(a==1&&b==2||a==3&&b==4)hinge=p.Bisector;
            else if(a==1&&b==3)hinge=p.Spine;
            else return null;
            if(!seam.OnAxis(p.Pivot,hinge))return null;
            PaperCreases.Add(p.Marks,seam.U,seam.V);
        }
        p.ContactState=new PaperCornerFan.Fan{Source=p.Split,Pivot=p.Pivot,Seams=topo.Seams};
        p.Groups=new PaperCornerFan.Motion{Group=groups.ToArray(),Count=5,Root=0};
        PaperCornerFan.CacheContacts(p.ContactState);
        FindGap(t,c,p,heightA,heightB,out float low,out float high);
        // Maintain the initial wall order. Try alternative asymmetric
        // openings of THIS packet only, never different paper components.
        float span=Mathf.Min(180,high-low);
        if(span<3)return null;
        float firstLow=Mathf.Clamp(-span*.5f,low,high-span);
        var ranges=new List<Vector2>{new Vector2(firstLow,firstLow+span),
            new Vector2(low,Mathf.Min(high,low+180)),
            new Vector2(Mathf.Max(low,high-180),high),
            new Vector2(Mathf.Max(low,-90),Mathf.Min(high,90))};
        bool aPositive=heightA>=heightB;
        if(Mathf.Abs(heightA-heightB)<PaperModel.Epsilon)aPositive=Vector3.Dot(camera-p.Pivot,normal)>=0;
        float best=0,bestA=0,bestB=0,bestLimit=0;
        var tested=new List<Vector2>();
        foreach(var range in ranges)
        {
            if(range.y-range.x<3||range.x>Join||range.y< -Join)continue;
            bool duplicate=false;foreach(var old in tested)if((old-range).sqrMagnitude<.01f){duplicate=true;break;}
            if(duplicate)continue;
            tested.Add(range);
            for(int sign=0;sign<(Mathf.Abs(heightA-heightB)<PaperModel.Epsilon?2:1);sign++)
            {
                bool pos=sign==0?aPositive:!aPositive;
                p.TargetA=pos?range.y:range.x;p.TargetB=pos?range.x:range.y;
                float limit=Sweep(p);
                float strength=Mathf.Abs(p.TargetA-p.TargetB)*limit/180;
                if(strength>best){best=strength;bestA=p.TargetA;bestB=p.TargetB;bestLimit=limit;}
                if(best>179.5f)break;
            }
            if(best>179.5f)break;
        }
        if(best<3)return null;
        p.TargetA=bestA;p.TargetB=bestB;p.MaxAngle=bestLimit;
        return p;
    }

    // Rotation of each outside sector is independent, but the moved spine
    // is the exact second spherical intersection of the bisectors' cones.
    // The azimuthal midpoint moves too, so a centre still stacked on one
    // ear can be brought into the gap as the two walls open.
    static bool Rotations(Plan p,float value,out Quaternion[] q)
    {
        q=new[]{Quaternion.identity,Quaternion.identity,Quaternion.identity,Quaternion.identity,Quaternion.identity};
        if(value<=.00001f)return true;
        float f=Mathf.Clamp01(value/180f),a=p.TargetA*f,b=p.TargetB*f;
        q[2]=Quaternion.AngleAxis(a,p.Axis);q[4]=Quaternion.AngleAxis(b,p.Axis);
        var ba=q[2]*p.Bisector;var bb=q[4]*p.Bisector;
        float separation=Mathf.Abs(a-b);
        float k=Mathf.Tan(p.Alpha*.5f*Mathf.Deg2Rad)*Mathf.Cos(separation*.5f*Mathf.Deg2Rad);
        if(separation>=179.9999f)k=0;
        var mid=Quaternion.AngleAxis((a+b)*.5f,p.Axis)*p.Perp;
        var spine=((1-k*k)*p.Axis+2*k*mid)/(1+k*k);
        if(!PaperCornerFan.Frame(ba,spine,out var fa)||!PaperCornerFan.Frame(bb,spine,out var fb))return false;
        q[1]=fa*Quaternion.Inverse(p.Frame);q[3]=fb*Quaternion.Inverse(p.Frame);
        return (q[1]*p.Spine-spine).sqrMagnitude<1e-7f&&(q[3]*p.Spine-spine).sqrMagnitude<1e-7f;
    }
    // Floating point drift in a previously folded sheet can separate
    // an on-axis endpoint by less than a micrometre. At a nearly flat
    // angle the plane intersection amplifies this error into an apparent
    // penetration. Only ignore that tiny contact AT the certified base
    // axis, and only for a sector rigidly hinged on that axis. Outside
    // this tolerance the original intersection test remains in force.
    static bool EdgesOutsideBase(Plan p,PaperModel.Face a,PaperModel.Face b)
    {
        const float e=.00002f;
        var n=b.Normal;var o=b.Vertices[0].Position;
        for(int i=0;i<a.Vertices.Count;i++)
        {
            var v=a.Vertices[i].Position;var w=a.Vertices[(i+1)%a.Vertices.Count].Position;
            float d=Vector3.Dot(v-o,n),f=Vector3.Dot(w-o,n);
            if(Mathf.Abs(d)<=e&&Mathf.Abs(f)<=e||d>e&&f>e||d< -e&&f< -e||
                Mathf.Abs(d-f)<1e-10f)continue;
            var hit=Vector3.Lerp(v,w,d/(d-f));bool inside=true;
            for(int j=0;j<b.Vertices.Count;j++)
            {
                var x=b.Vertices[j].Position;var y=b.Vertices[(j+1)%b.Vertices.Count].Position;
                if(Vector3.Dot(Vector3.Cross((y-x).normalized,hit-x),n)<=e)
                {inside=false;break;}
            }
            if(!inside)continue;
            if(Vector3.Cross(hit-p.Pivot,p.Axis).sqrMagnitude<=Join*Join&&
               (Vector3.Cross(v-p.Pivot,p.Axis).sqrMagnitude<=Join*Join||
                Vector3.Cross(w-p.Pivot,p.Axis).sqrMagnitude<=Join*Join))continue;
            return true;
        }
        return false;
    }

    static bool Clear(Plan p,Quaternion[] q,List<PaperModel.Face> faces,bool first)
    {
        if(PaperCornerFan.Clear(p.ContactState,p.Groups,q,faces,first))return true;
        if(p.PacketCount<2)return false;
        // Re-run the exact initial stack-order check; a failed layer-order
        // check never becomes legal just because we allow axis contact.
        if(first)foreach(var c in p.ContactState.Contacts)
        {
            int ga=p.Groups.Group[c.A],gb=p.Groups.Group[c.B];
            if(ga==gb||Mathf.Abs(c.Height)<Mathf.Max(PaperModel.Epsilon,p.Split.LayerSpacing*.15f))continue;
            float h=Vector3.Dot(PaperCornerFan.Position(p.ContactState,q[gb],c.Point)-
                PaperCornerFan.Position(p.ContactState,q[ga],c.Point),q[ga]*c.Normal);
            if(Mathf.Abs(h)>PaperModel.Epsilon&&h*c.Height<0)return false;
        }
        var bounds=new Bounds[faces.Count];
        for(int i=0;i<faces.Count;i++)
        {
            bounds[i]=new Bounds(faces[i].Vertices[0].Position,Vector3.zero);
            foreach(var v in faces[i].Vertices)bounds[i].Encapsulate(v.Position);
            bounds[i].Expand(Join*2);
        }
        for(int i=0;i<faces.Count;i++)for(int j=i+1;j<faces.Count;j++)
        {
            int a=p.Groups.Group[i],b=p.Groups.Group[j];
            if(a==b||!bounds[i].Intersects(bounds[j])||
                !PaperIntersection.Crosses(faces[i],faces[j]))continue;
            bool baseContact=a==0&&(b==2||b==4)||b==0&&(a==2||a==4);
            if(!baseContact||EdgesOutsideBase(p,faces[i],faces[j])||
                EdgesOutsideBase(p,faces[j],faces[i]))return false;
        }
        return true;
    }

    static bool Pose(Plan p,float value,bool first,bool finish,out PaperModel result)
    {
        result=p.Split;
        if(value<=.00001f)return true;
        if(!Rotations(p,value,out var q))return false;
        var faces=PaperCornerFan.Pose(p.ContactState,p.Groups,q);
        if(!Clear(p,q,faces,first))return false;
        foreach(var seam in p.ContactState.Seams)
        {
            Quaternion a=q[p.Groups.Group[seam.A]],b=q[p.Groups.Group[seam.B]];
            if((PaperCornerFan.Position(p.ContactState,a,seam.P)-PaperCornerFan.Position(p.ContactState,b,seam.R)).sqrMagnitude>1e-8f||
               (PaperCornerFan.Position(p.ContactState,a,seam.Q)-PaperCornerFan.Position(p.ContactState,b,seam.S)).sqrMagnitude>1e-8f)return false;
        }
        if(finish)
        {
            if(!Rotations(p,Mathf.Max(0,value-.5f),out var before)||
               !PaperCornerFan.Space(p.ContactState,p.Groups,faces,q,before))return false;
            for(int i=0;i<faces.Count;i++)
            {
                if(p.Groups.Group[i]!=0)continue;
                bool contact=false;
                for(int j=0;j<faces.Count;j++)
                {
                    if(p.Groups.Group[j]==0||!Planar(faces[j],faces[i].Vertices[0].Position,faces[i].Normal))continue;
                    if(FoldSolver.OverlapOnPlane(faces[i],faces[j],faces[i].Normal)&&
                       FoldSolver.OverlapOnPlane(faces[j],faces[i],faces[i].Normal)){contact=true;break;}
                }
                if(!contact)faces[i]=p.Split.Faces[i];
            }
        }
        result=new PaperModel(faces,p.Split.LayerSpacing);
        return Mathf.Abs(result.Area()-p.Original.Area())<Mathf.Max(.00002f,p.Original.Area()*.0001f);
    }
    static float Sweep(Plan p)
    {
        float safe=0;
        // Check the whole path, not just the desired endpoint. Contact
        // order at the first tiny step rules out lifting through an ear.
        for(int i=1;i<=90;i++)
        {
            float angle=i*2f;
            if(!Pose(p,angle,i==1,false,out _))
            {
                float bad=angle;
                for(int j=0;j<5;j++)
                {
                    float mid=(safe+bad)*.5f;
                    if(Pose(p,mid,safe==0,false,out _))safe=mid;else bad=mid;
                }
                break;
            }
            safe=angle;
        }
        // At a flat endpoint the rank of overlapping layers must also be
        // consistent. Stop a small distance earlier if exact contact fails.
        for(int i=0;i<5&&safe>0;i++)
        {
            if(Pose(p,safe,safe<=2,true,out _))return safe;
            safe=Mathf.Max(0,safe-.5f);
        }
        return 0;
    }
    internal static bool TryAngle(Plan p,float angle,out PaperModel result,out float actual)
    {
        actual=Mathf.Clamp(angle,0,p.MaxAngle);
        if(Pose(p,actual,actual<=2,true,out result))return true;
        // Never skip to a different flap, nor use a preview from an old
        // unrelated operation if a thin coplanar contact is constrained.
        for(int i=0;i<3;i++)
        {
            actual=Mathf.Max(0,actual-.25f);
            if(Pose(p,actual,actual<=2,true,out result))return true;
        }
        actual=0;result=p.Split;return false;
    }
}
