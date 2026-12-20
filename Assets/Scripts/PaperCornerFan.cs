using System;
using System.Collections.Generic;
using UnityEngine;

// Spatial vertex manipulation. Material adjacency is always retained: coincident
// corners are not welded. Every moving body is a rigid group of original faces.
internal static class PaperCornerFan
{
    internal sealed class Fan
    {
        internal PaperModel Source;
        internal int Anchor;
        internal Vector2 Corner;
        internal Vector3 Pivot, Camera;
        internal readonly List<Joint> Joints=new List<Joint>();
        internal PaperHingeSolver.Plan First;
        internal readonly List<Motion> Motions=new List<Motion>();
        internal int Active=-1, Direction;
        internal readonly List<int> Options=new List<int>();
        internal int OptionIndex;
        internal bool OptionsReady;
        internal float ActualDelta;
        internal bool Limited;
        internal readonly List<Contact> Contacts=new List<Contact>();
        internal List<PaperTopology.Seam> Seams;
    }
    internal sealed class Joint
    {
        internal int A,B,FaceA,FaceB;
        internal Vector3 Axis,End;
        internal PaperTopology.Seam Seam;
        internal int Other(int group)=>group==A?B:A;
        internal int Face(int group)=>group==A?FaceA:FaceB;
    }
    internal sealed class Motion
    {
        internal int[] Group;
        internal int Count,Root;
        internal List<Joint> Links;
        internal int[] Order; // root, then children (or ordered ring)
        internal Joint[] Parent;
        internal Vector3[] Rays;
        internal Quaternion[] Frames;
        internal float[] Initial,Sign;
        internal bool Closed;
        internal int Branch;
        internal bool CanOpen,CanClose;
        internal readonly HashSet<int> MovingFaces=new HashSet<int>();
    }
    internal struct Contact
    {
        internal int A,B;
        internal Vector3 Point,Normal;
        internal float Height;
    }
    const float Join=PaperTopology.Join;
    static int Find(int[] parent,int x)
    {while(parent[x]!=x){parent[x]=parent[parent[x]];x=parent[x];}return x;}
    static void Union(int[] p,int a,int b){p[Find(p,a)]=Find(p,b);}
    static int[] Parents(int n){var p=new int[n];for(int i=0;i<n;i++)p[i]=i;return p;}
    static bool SameMaterialAxis(PaperTopology.Seam a,PaperTopology.Seam b)
    {
        var d=(a.V-a.U).normalized;
        var u=b.U-a.U;var v=b.V-a.U;
        return Mathf.Abs(d.x*u.y-d.y*u.x)<PaperModel.Epsilon*2 &&
               Mathf.Abs(d.x*v.y-d.y*v.x)<PaperModel.Epsilon*2;
    }
    internal static Fan Build(PaperTopology topology,PaperPicker.Hit hit,
        IReadOnlyList<Vector4> marks,Vector3 camera)
    {
        if(hit.Type!=PaperPicker.Kind.Corner||hit.Face<0||hit.Face>=topology.Model.Faces.Count)return null;
        var fan=new Fan{Source=topology.Model,Anchor=hit.Face,Corner=hit.UV,Pivot=hit.Point,Camera=camera,Seams=topology.Seams};
        // Include all actual crease rays through the mathematical position,
        // even when the coincident tips have different UV coordinates.
        var radial=new List<PaperTopology.Seam>();
        foreach(var s in topology.Seams)
            if(s.Crease && PaperTopology.SegmentDistanceSq(fan.Pivot,s.P,s.Q)<=Join*Join &&
                s.OnAxis(fan.Pivot,(s.Q-s.P).normalized))
                radial.Add(s);
        if(radial.Count==0)return null;
        var cut=new HashSet<PaperTopology.Seam>(radial);
        foreach(var s in topology.Seams)
        {
            if(!s.Crease||cut.Contains(s))continue;
            foreach(var r in radial)
                if(SameMaterialAxis(r,s)&&s.OnAxis(fan.Pivot,(r.Q-r.P).normalized))
                {cut.Add(s);break;}
        }
        var parent=Parents(fan.Source.Faces.Count);
        foreach(var s in topology.Seams)if(!cut.Contains(s))Union(parent,s.A,s.B);
        var ids=new Dictionary<int,int>();var group=new int[parent.Length];
        for(int i=0;i<group.Length;i++)
        {
            int root=Find(parent,i);
            if(!ids.TryGetValue(root,out int id)){id=ids.Count;ids.Add(root,id);}
            group[i]=id;
        }
        var links=new List<Joint>();
        foreach(var s in topology.Seams)
        {
            if(!cut.Contains(s)||group[s.A]==group[s.B])continue;
            var end=(s.P-fan.Pivot).sqrMagnitude>(s.Q-fan.Pivot).sqrMagnitude?s.P:s.Q;
            var axis=(end-fan.Pivot).normalized;
            if(axis.sqrMagnitude<.99f)continue;
            bool dup=false;
            foreach(var j in links)
                if((j.A==group[s.A]&&j.B==group[s.B]||j.A==group[s.B]&&j.B==group[s.A])&&
                   Vector3.Cross(j.Axis,axis).sqrMagnitude<1e-8f)
                {if((end-fan.Pivot).sqrMagnitude>(j.End-fan.Pivot).sqrMagnitude)j.End=end;dup=true;break;}
            if(!dup)links.Add(new Joint{A=group[s.A],B=group[s.B],FaceA=s.A,FaceB=s.B,Axis=axis,End=end,Seam=s});
        }
        // Stable material ordering, not the incidental order of faces produced by clipping.
        links.Sort((a,b)=>CompareSeams(a.Seam,b.Seam));
        int count=ids.Count;
        if(count<2)return null;
        // A tree has independent relative rotations, but they must all be
        // evaluated in the same frame and checked as a single motion.
        if(links.Count==count-1)AddTree(fan,group,count,links);
        else
        {
            AddCycle(fan,group,count,links);
            // Higher-valence simple rings: lock unused creases, and try a
            // four-hinge submechanism without creating any new crease.
            if(count>4&&count<=12&&links.Count==count)
            {
                int attempted=0;
                for(int a=0;a<links.Count-3&&attempted<80&&fan.Motions.Count<18;a++)
                for(int b=a+1;b<links.Count-2&&attempted<80&&fan.Motions.Count<18;b++)
                for(int c=b+1;c<links.Count-1&&attempted<80&&fan.Motions.Count<18;c++)
                for(int d=c+1;d<links.Count&&attempted<80&&fan.Motions.Count<18;d++)
                {
                    attempted++;
                    var locked=Parents(count);
                    for(int i=0;i<links.Count;i++)
                        if(i!=a&&i!=b&&i!=c&&i!=d)Union(locked,links[i].A,links[i].B);
                    var remap=new Dictionary<int,int>();var ng=new int[group.Length];
                    for(int i=0;i<ng.Length;i++)
                    {int r=Find(locked,group[i]);if(!remap.TryGetValue(r,out int id)){id=remap.Count;remap.Add(r,id);}ng[i]=id;}
                    if(remap.Count!=4)continue;
                    var nl=new List<Joint>();
                    foreach(int i in new[]{a,b,c,d})
                    {
                        var j=links[i];
                        int x=ng[j.FaceA],y=ng[j.FaceB];if(x==y)continue;
                        nl.Add(new Joint{A=x,B=y,FaceA=j.FaceA,FaceB=j.FaceB,Axis=j.Axis,End=j.End,Seam=j.Seam});
                    }
                    AddCycle(fan,ng,4,nl);
                }
            }
        }
        if(fan.Motions.Count==0)return null;
        fan.Joints.AddRange(links);
        SetGuide(fan,fan.Motions[0]);
        CacheContacts(fan);
        return fan;
    }
    static int ComparePoint(Vector2 a,Vector2 b)
    {
        int x=a.x.CompareTo(b.x);return x!=0?x:a.y.CompareTo(b.y);
    }
    static int CompareSeams(PaperTopology.Seam a,PaperTopology.Seam b)
    {
        Vector2 a0=a.U,a1=a.V,b0=b.U,b1=b.V;
        if(ComparePoint(a0,a1)>0){var t=a0;a0=a1;a1=t;}
        if(ComparePoint(b0,b1)>0){var t=b0;b0=b1;b1=t;}
        int c=ComparePoint(a0,b0);return c!=0?c:ComparePoint(a1,b1);
    }
    internal static void CacheContacts(Fan fan)
    {
        fan.Contacts.Clear();
        for(int a=0;a<fan.Source.Faces.Count;a++)for(int b=a+1;b<fan.Source.Faces.Count;b++)
        {
            var f=fan.Source.Faces[a];var g=fan.Source.Faces[b];
            if(Touch(f,g,out var p))
                fan.Contacts.Add(new Contact{A=a,B=b,Point=p,Normal=f.Normal,
                    Height=Vector3.Dot(g.VisualOffset-f.VisualOffset,f.Normal)});
        }
    }
    static void SetGuide(Fan f,Motion m)
    {
        var j=m.Parent[1];
        f.First=new PaperHingeSolver.Plan{Source=f.Source,Seed=f.Anchor,MovingFace=j.Face(m.Order[1]),
            FixedFace=j.Face(m.Root),Origin=f.Pivot,End=j.End,Axis=j.Axis,InitialAngle=m.Initial[1]};
    }
    static void AddTree(Fan f,int[] group,int count,List<Joint> links)
    {
        var m=new Motion{Group=group,Count=count,Root=group[f.Anchor],Links=links,Order=new int[count],
            Parent=new Joint[count],Initial=new float[count],Sign=new float[count]};
        var visited=new HashSet<int>{m.Root};m.Order[0]=m.Root;int n=1;
        for(int k=0;k<n;k++)
            foreach(var j in links)
            {
                if(j.A!=m.Order[k]&&j.B!=m.Order[k])continue;
                int child=j.Other(m.Order[k]);if(!visited.Add(child))continue;
                m.Order[n]=child;m.Parent[n]=j;Angle(f,m,n,m.Order[k]);n++;
            }
        if(n==count)
        {
            f.Motions.Add(m);
            // At a flat hinge the direction is ambiguous. Try the opposite
            // branch only when the preferred opening is obstructed.
            for(int i=1;i<count&&f.Motions.Count<9;i++)
                if(m.Initial[i]<.05f||m.Initial[i]>179.95f)
                {
                    var sign=(float[])m.Sign.Clone();sign[i]=-sign[i];
                    f.Motions.Add(new Motion{Group=m.Group,Count=m.Count,Root=m.Root,Links=m.Links,
                        Order=m.Order,Parent=m.Parent,Initial=m.Initial,Sign=sign});
                }
        }
    }
    static void Angle(Fan f,Motion m,int i,int parent)
    {
        var j=m.Parent[i];
        var a=f.Source.Faces[j.Face(m.Order[i])];var b=f.Source.Faces[j.Face(parent)];
        m.Initial[i]=Vector3.Angle(b.Normal,a.Normal);
        m.Sign[i]=PaperHingeSolver.FoldSign(a,b,f.Pivot,j.Axis,m.Initial[i],f.Camera);
    }
    static void AddCycle(Fan f,int[] group,int count,List<Joint> links)
    {
        if(count!=4||links.Count!=4)return;
        var root=group[f.Anchor];var degree=new int[count];
        foreach(var j in links){degree[j.A]++;degree[j.B]++;}
        foreach(int d in degree)if(d!=2)return;
        foreach(var first in links)
        {
            if(first.A!=root&&first.B!=root)continue;
            var m=new Motion{Group=group,Count=4,Root=root,Links=links,Closed=true,
                Order=new int[4],Parent=new Joint[4],Rays=new Vector3[4],Frames=new Quaternion[4],
                Initial=new float[4],Sign=new float[4]};
            m.Order[0]=root;m.Parent[1]=first;m.Order[1]=first.Other(root);
            bool valid=true;
            for(int i=2;i<=4;i++)
            {
                Joint next=null;
                foreach(var j in links)if(j!=m.Parent[i-1]&&(j.A==m.Order[i-1]||j.B==m.Order[i-1])){next=j;break;}
                if(next==null){valid=false;break;}
                int g=next.Other(m.Order[i-1]);
                if(i==4){if(g!=root)valid=false;m.Parent[0]=next;}
                else {if(g==root){valid=false;break;}m.Parent[i]=next;m.Order[i]=g;}
            }
            if(!valid)continue;
            for(int i=0;i<4;i++)m.Rays[i]=m.Parent[i].Axis;
            for(int i=0;i<4;i++)
            {
                if(!Frame(m.Rays[i],m.Rays[(i+1)%4],out m.Frames[i])){valid=false;break;}
            }
            if(!valid)continue;
            Angle(f,m,1,root);
            // At a flat start, either branch may be the legal opening.
            f.Motions.Add(m);
            if(m.Initial[1]<.05f||m.Initial[1]>179.95f)
            {
                var other=new Motion{Group=m.Group,Count=m.Count,Root=m.Root,Links=m.Links,
                    Closed=true,Order=m.Order,Parent=m.Parent,Rays=m.Rays,Frames=m.Frames,
                    Initial=m.Initial,Sign=new[]{0f,-m.Sign[1],0f,0f},Branch=1};
                f.Motions.Add(other);
            }
        }
    }
    internal static bool Frame(Vector3 a,Vector3 b,out Quaternion frame)
    {
        var n=Vector3.Cross(a,b);
        if(n.sqrMagnitude<1e-10f){frame=Quaternion.identity;return false;}
        frame=Quaternion.LookRotation(a,n.normalized);return true;
    }
    static bool Solve(Motion m,float amount,ref Vector3 previousRay,out Quaternion[] q)
    {
        q=new Quaternion[m.Count];for(int i=0;i<q.Length;i++)q[i]=Quaternion.identity;
        if(!m.Closed)
        {
            for(int i=1;i<m.Count;i++)
            {
                var j=m.Parent[i];int g=m.Order[i];int p=j.Other(g);
                float desired=Mathf.Lerp(m.Initial[i],amount>=0?180f:0f,Mathf.Abs(amount)/180f);
                float delta=(desired-m.Initial[i])*m.Sign[i];
                q[g]=q[p]*Quaternion.AngleAxis(delta,j.Axis);
            }
            return true;
        }
        float dlt=(Mathf.Clamp(m.Initial[1]+amount,0,180)-m.Initial[1])*m.Sign[1];
        var r0=m.Rays[0];var r1=m.Rays[1];var r2=Quaternion.AngleAxis(dlt,r1)*m.Rays[2];
        double c0=Vector3.Dot(m.Rays[0],m.Rays[3]),c2=Vector3.Dot(m.Rays[2],m.Rays[3]);
        double dot=Vector3.Dot(r0,r2);var cross=Vector3.Cross(r0,r2);double sin=cross.magnitude;
        Vector3 r3;
        if(sin<1e-6)
        {
            if(Math.Abs(c2-dot*c0)>2e-5)return false;
            var lateral=Vector3.ProjectOnPlane(previousRay,r0).normalized;
            if(lateral.sqrMagnitude<.9f)return false;
            r3=(r0*(float)c0+lateral*(float)Math.Sqrt(Math.Max(0,1-c0*c0))).normalized;
        }
        else
        {
            var e=Vector3.Cross(cross.normalized,r0).normalized;
            double b=(c2-dot*c0)/sin,rem=1-c0*c0-b*b;
            if(rem< -2e-5)return false;
            var middle=r0*(float)c0+e*(float)b;
            var side=cross.normalized*(float)Math.Sqrt(Math.Max(0,rem));
            var plus=(middle+side).normalized;var minus=(middle-side).normalized;
            r3=Vector3.Dot(plus,previousRay)>=Vector3.Dot(minus,previousRay)?plus:minus;
        }
        var rays=new[]{r0,r1,r2,r3};
        for(int i=1;i<4;i++)
        {
            if(!Frame(rays[i],rays[(i+1)%4],out var frame))return false;
            q[m.Order[i]]=frame*Quaternion.Inverse(m.Frames[i]);
            if((q[m.Order[i]]*m.Rays[(i+1)%4]-rays[(i+1)%4]).magnitude>Join*.7f)return false;
        }
        previousRay=r3;return true;
    }
    internal static Vector3 Position(Fan f,Quaternion q,Vector3 p)=>f.Pivot+q*(p-f.Pivot);
    internal static List<PaperModel.Face> Pose(Fan f,Motion m,Quaternion[] q)
    {
        var faces=new List<PaperModel.Face>(f.Source.Faces);
        for(int i=0;i<faces.Count;i++)
            if(m.Group[i]!=m.Root)faces[i]=faces[i].Rotate(f.Pivot,q[m.Group[i]]);
        return faces;
    }
    internal static bool Clear(Fan f,Motion m,Quaternion[] q,List<PaperModel.Face> faces,bool first)
    {
        if(first)foreach(var c in f.Contacts)
        {
            if(m.Group[c.A]==m.Group[c.B]||Mathf.Abs(c.Height)<Mathf.Max(PaperModel.Epsilon,f.Source.LayerSpacing*.15f))continue;
            var a=q[m.Group[c.A]];var b=q[m.Group[c.B]];
            // Original coincident layers cannot swap ordering while they are
            // still close; use relative motion in A's moving reference frame.
            float h=Vector3.Dot(Position(f,b,c.Point)-Position(f,a,c.Point),a*c.Normal);
            if(Mathf.Abs(h)>PaperModel.Epsilon&&h*c.Height<0)return false;
        }
        var bounds=new Bounds[faces.Count];
        for(int i=0;i<faces.Count;i++)
        {
            bounds[i]=new Bounds(faces[i].Vertices[0].Position,Vector3.zero);
            foreach(var v in faces[i].Vertices)bounds[i].Encapsulate(v.Position);
            bounds[i].Expand(Join*2);
        }
        for(int a=0;a<faces.Count;a++)for(int b=a+1;b<faces.Count;b++)
            if(m.Group[a]!=m.Group[b]&&bounds[a].Intersects(bounds[b])&&
                PaperIntersection.Crosses(faces[a],faces[b]))return false;
        return true;
    }
    // Compute a real point inside the overlap via convex polygon clipping.
    static bool Touch(PaperModel.Face a,PaperModel.Face b,out Vector3 point)
    {
        point=Vector3.zero;var n=a.Normal;var origin=a.Vertices[0].Position;
        if(Mathf.Abs(Vector3.Dot(n,b.Normal))<.99999f)return false;
        foreach(var v in b.Vertices)if(Mathf.Abs(Vector3.Dot(v.Position-origin,n))>Join)return false;
        var p=new List<Vector3>();foreach(var v in a.Vertices)p.Add(v.Position);
        for(int i=0;i<b.Vertices.Count&&p.Count>0;i++)
        {
            var start=b.Vertices[i].Position;var end=b.Vertices[(i+1)%b.Vertices.Count].Position;
            var inward=Vector3.Cross(b.Normal,(end-start).normalized);
            var clipped=new List<Vector3>();
            for(int j=0;j<p.Count;j++)
            {
                var x=p[j];var y=p[(j+1)%p.Count];
                float dx=Vector3.Dot(x-start,inward),dy=Vector3.Dot(y-start,inward);
                if(dx>=0)clipped.Add(x);
                if((dx<0)!=(dy<0))clipped.Add(Vector3.Lerp(x,y,dx/(dx-dy)));
            }
            p=clipped;
        }
        if(p.Count<3)return false;
        float area=0;for(int i=1;i<p.Count-1;i++)area+=Vector3.Cross(p[i]-p[0],p[i+1]-p[0]).magnitude;
        if(area<1e-8f)return false;
        foreach(var v in p)point+=v;point/=p.Count;return true;
    }
    // Rank overlapping coplanar faces at an endpoint by the direction of
    // arrival. Equalities are resolved using the previous visual order.
    internal static bool Space(Fan f,Motion m,List<PaperModel.Face> faces,Quaternion[] q,Quaternion[] before)
    {
        int n=faces.Count;var seen=new bool[n];
        for(int i=0;i<n;i++)
        {
            if(seen[i])continue;
            var normal=faces[i].Normal;var origin=faces[i].Vertices[0].Position;
            var set=new List<int>{i};seen[i]=true;
            for(int j=i+1;j<n;j++)
                if(!seen[j]&&Mathf.Abs(Vector3.Dot(normal,faces[j].Normal))>.99999f&&
                   Mathf.Abs(Vector3.Dot(faces[j].Vertices[0].Position-origin,normal))<=Join)
                {seen[j]=true;set.Add(j);}
            if(set.Count<2)continue;
            var above=new List<Vector2Int>();var h=new float[n];
            foreach(int a in set)h[a]=Vector3.Dot(faces[a].VisualOffset,normal);
            for(int a0=0;a0<set.Count;a0++)for(int b0=a0+1;b0<set.Count;b0++)
            {
                int a=set[a0],b=set[b0];
                if(!Touch(faces[a],faces[b],out var p))continue;
                int ga=m.Group[a],gb=m.Group[b];
                var pa=Position(f,before[ga]*Quaternion.Inverse(q[ga]),p);
                var pb=Position(f,before[gb]*Quaternion.Inverse(q[gb]),p);
                float dh=Vector3.Dot(pb-pa,normal);
                if(Mathf.Abs(dh)<PaperModel.Epsilon)dh=h[b]-h[a];
                above.Add(dh>=0?new Vector2Int(a,b):new Vector2Int(b,a));
            }
            if(above.Count==0)continue;
            var rank=new int[n];bool changed=false;
            for(int k=0;k<set.Count;k++)
            {
                changed=false;
                foreach(var e in above)if(rank[e.y]<=rank[e.x]){rank[e.y]=rank[e.x]+1;changed=true;}
                if(!changed)break;
            }
            if(changed)return false;
            int anchor=set[0];foreach(int a in set)if(m.Group[a]==m.Root){anchor=a;break;}
            float baseH=h[anchor]-rank[anchor]*f.Source.LayerSpacing;
            // Do not change unaffected coplanar faces that do not overlap.
            var involved=new HashSet<int>();foreach(var e in above){involved.Add(e.x);involved.Add(e.y);}
            foreach(int a in involved)faces[a]=faces[a].WithOffset(faces[a].VisualOffset+
                normal*(baseH+rank[a]*f.Source.LayerSpacing-h[a]));
        }
        return true;
    }
    static bool Step(Fan f,Motion m,float angle,Vector3 ray,bool first,
        out Vector3 nextRay,out Quaternion[] q,out List<PaperModel.Face> faces)
    {
        nextRay=ray;faces=null;
        if(!Solve(m,angle,ref nextRay,out q))return false;
        faces=Pose(f,m,q);
        if(!Clear(f,m,q,faces,first))return false;
        foreach(var seam in f.Seams)
        {
            var qa=q[m.Group[seam.A]];var qb=q[m.Group[seam.B]];
            if((Position(f,qa,seam.P)-Position(f,qb,seam.R)).sqrMagnitude>1e-8f||
               (Position(f,qa,seam.Q)-Position(f,qb,seam.S)).sqrMagnitude>1e-8f)return false;
        }
        return true;
    }
    static bool FinishPose(Fan f,Motion m,List<PaperModel.Face> raw,Quaternion[] q,
        Quaternion[] before,out PaperModel result)
    {
        result=f.Source;
        if(raw==null)return false;
        var faces=new List<PaperModel.Face>(raw);
        if(!Space(f,m,faces,q,before))return false;
        var candidate=new PaperModel(faces,f.Source.LayerSpacing);
        if(!FoldSolver.SeamsIntact(candidate)||Mathf.Abs(candidate.Area()-f.Source.Area())>
            Mathf.Max(.00002f,f.Source.Area()*.0001f))return false;
        result=candidate;return true;
    }
    static float Run(Fan f,Motion m,float amount,out PaperModel result)
    {
        result=f.Source;
        float limit=0;
        for(int i=1;i<(m.Closed?2:m.Count);i++)
            limit=Mathf.Max(limit,amount>0?180-m.Initial[i]:m.Initial[i]);
        if(!m.Closed&&limit>.05f)limit=180f;
        amount=Mathf.Clamp(amount,-limit,limit);
        if(Mathf.Abs(amount)<.05f)return 0;
        int steps=Mathf.Max(1,Mathf.CeilToInt(Mathf.Abs(amount)/4f));
        Quaternion[] prev=new Quaternion[m.Count];for(int i=0;i<prev.Length;i++)prev[i]=Quaternion.identity;
        Quaternion[] before=prev,olderBefore=prev,olderQ=prev;
        List<PaperModel.Face> last=null,older=null;
        float actual=0,olderAmount=0;var ray=m.Closed?m.Rays[3]:Vector3.zero;
        for(int step=1;step<=steps;step++)
        {
            float a=Mathf.Sign(amount)*Mathf.Min(Mathf.Abs(amount),step*4f);
            if(!Step(f,m,a,ray,actual==0,out var nextRay,out var q,out var faces))
            {
                // Refine a collision / kinematic limit from its safe side.
                // Fixed grid + binary search avoids a jump back to zero near a limit.
                float lo=actual,hi=a;var baseRay=ray;var baseQ=prev;bool first=actual==0;
                for(int k=0;k<5;k++)
                {
                    float mid=(lo+hi)*.5f;
                    if(Step(f,m,mid,baseRay,first,out var r,out var mq,out var mf))
                    {
                        lo=mid;older=last;olderAmount=actual;olderQ=prev;olderBefore=before;
                        last=mf;actual=mid;prev=mq;before=baseQ;
                    }
                    else hi=mid;
                }
                break;
            }
            bool moved=false;for(int i=0;i<q.Length;i++)if(Quaternion.Angle(q[i],Quaternion.identity)>.01f){moved=true;break;}
            if(!moved)continue;
            older=last;olderAmount=actual;olderQ=prev;olderBefore=before;
            last=faces;before=prev;prev=q;ray=nextRay;actual=a;
        }
        if(Mathf.Abs(actual)>=.05f&&FinishPose(f,m,last,prev,before,out result))return actual;
        // A flat endpoint may have inconsistent layer ordering even if the
        // rigid motion is valid. Keep the preceding safe pose, not the source.
        if(Mathf.Abs(olderAmount)>=.05f&&FinishPose(f,m,older,olderQ,olderBefore,out result))return olderAmount;
        return 0;
    }
    // Edit the last committed vertex motion from its original snapshot.
    internal static bool TryFixed(Fan f,int index,float amount,out PaperModel result,out float actual)
    {
        result=f.Source;actual=0;
        if(index<0||index>=f.Motions.Count)return false;
        if(Mathf.Abs(amount)<.05f)return true;
        actual=Run(f,f.Motions[index],amount,out result);
        return Mathf.Abs(actual)>.05f;
    }
    // Preview a few degrees in each direction BEFORE the player drags.
    // The returned options are explicit, not switched according to drag distance.
    internal static bool PrepareOptions(Fan f)
    {
        if(f.OptionsReady)return f.Options.Count>0;
        f.OptionsReady=true;
        var poses=new List<PaperModel[]>();var opening=new List<int>();var closing=new List<int>();
        var ranges=new Dictionary<int,float>();
        for(int i=0;i<f.Motions.Count;i++)
        {
            var m=f.Motions[i];
            float open=Run(f,m,-24f,out var op),close=Run(f,m,24f,out var cl);
            m.CanOpen=open< -1f;m.CanClose=close>1f;
            ranges[i]=m.CanOpen?-open:close;
            if(!m.CanOpen&&!m.CanClose)continue;
            bool dup=false;
            foreach(var pair in poses)
                if(SamePose(pair[0],op)&&SamePose(pair[1],cl)){dup=true;break;}
            if(dup)continue;
            poses.Add(new[]{op,cl});
            for(int j=0;j<f.Source.Faces.Count;j++)
                if(!SameFace(f.Source.Faces[j],op.Faces[j])||!SameFace(f.Source.Faces[j],cl.Faces[j]))
                    m.MovingFaces.Add(j);
            if(m.CanOpen)opening.Add(i);else closing.Add(i);
        }
        opening.Sort((a,b)=>{int c=ranges[b].CompareTo(ranges[a]);return c!=0?c:a.CompareTo(b);});
        closing.Sort((a,b)=>{int c=ranges[b].CompareTo(ranges[a]);return c!=0?c:a.CompareTo(b);});
        f.Options.AddRange(opening);f.Options.AddRange(closing);
        if(f.Options.Count==0)return false;
        Select(f,0);return true;
    }
    static bool SameFace(PaperModel.Face a,PaperModel.Face b)
    {
        if(a.Vertices.Count!=b.Vertices.Count)return false;
        for(int i=0;i<a.Vertices.Count;i++)
            if((a.Vertices[i].Position-b.Vertices[i].Position).sqrMagnitude>1e-8f)return false;
        return true;
    }
    static bool SamePose(PaperModel a,PaperModel b)
    {
        if(ReferenceEquals(a,b))return true;
        if(a.Faces.Count!=b.Faces.Count)return false;
        for(int i=0;i<a.Faces.Count;i++)if(!SameFace(a.Faces[i],b.Faces[i]))return false;
        return true;
    }
    internal static void Select(Fan f,int option)
    {
        if(f.Options.Count==0)return;
        f.OptionIndex=(option%f.Options.Count+f.Options.Count)%f.Options.Count;
        f.Active=f.Options[f.OptionIndex];f.ActualDelta=0;f.Limited=false;
        SetGuide(f,f.Motions[f.Active]);
    }
    internal static bool TryDelta(Fan f,float amount,out PaperModel result)
    {
        result=f.Source;f.ActualDelta=0;f.Limited=false;
        if(!PrepareOptions(f)){f.Limited=true;return false;}
        if(Mathf.Abs(amount)<.05f)return true;
        // Choose the natural viable branch once, based on the first pull.
        // No tab, no repeat clicks, no branch changes mid-drag.
        if(f.Direction==0)
        {
            f.Direction=amount>0?1:-1;
            for(int i=0;i<f.Options.Count;i++)
            {
                var m=f.Motions[f.Options[i]];
                if(amount<0?m.CanOpen:m.CanClose){Select(f,i);break;}
            }
        }
        f.ActualDelta=Run(f,f.Motions[f.Active],amount,out result);
        f.Limited=Mathf.Abs(f.ActualDelta-amount)>.1f;
        return true;
    }
}
