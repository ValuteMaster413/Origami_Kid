using System.Collections.Generic;
using UnityEngine;

// Material topology, not coincidence of the displayed vertices.
// A T junction can join several fragments of an original crease.
internal sealed class PaperTopology
{
    internal const float Join = .00012f;
    const float E = PaperModel.Epsilon;

    internal sealed class Seam
    {
        internal int A, B;
        internal Vector3 P, Q, R, S;
        internal Vector2 U, V;
        internal bool Crease;
        internal int Other(int i) => i == A ? B : i == B ? A : -1;
        internal bool OnAxis(Vector3 p, Vector3 axis)
            => Vector3.Cross(P-p,axis).magnitude<=Join &&
               Vector3.Cross(Q-p,axis).magnitude<=Join &&
               Vector3.Cross(R-p,axis).magnitude<=Join &&
               Vector3.Cross(S-p,axis).magnitude<=Join;
    }
    internal struct Edge
    {
        internal int Face;
        internal Vector3 A, B;
        internal Vector2 U, V;
        internal bool Crease;
    }

    internal readonly PaperModel Model;
    internal readonly List<Seam> Seams=new List<Seam>();
    internal readonly List<Edge> Edges=new List<Edge>();
    internal readonly List<Seam>[] Neighbors;

    internal PaperTopology(PaperModel model,IReadOnlyList<Vector4> marks)
    {
        Model=model;
        Neighbors=new List<Seam>[model.Faces.Count];
        var mins=new Vector2[model.Faces.Count];
        var maxs=new Vector2[model.Faces.Count];
        for(int i=0;i<model.Faces.Count;i++)
        {
            Neighbors[i]=new List<Seam>();
            var v=model.Faces[i].Vertices;
            mins[i]=maxs[i]=v[0].UV;
            for(int j=0;j<v.Count;j++)
            {
                var a=v[j];var b=v[(j+1)%v.Count];
                mins[i]=Vector2.Min(mins[i],a.UV);maxs[i]=Vector2.Max(maxs[i],a.UV);
                if(Boundary(a.UV,b.UV))
                    Edges.Add(new Edge{Face=i,A=a.Position,B=b.Position,U=a.UV,V=b.UV});
            }
        }
        for(int a=0;a<model.Faces.Count;a++)for(int b=a+1;b<model.Faces.Count;b++)
        {
            if(maxs[a].x<mins[b].x-E||maxs[b].x<mins[a].x-E||
                maxs[a].y<mins[b].y-E||maxs[b].y<mins[a].y-E)continue;
            var av=model.Faces[a].Vertices;var bv=model.Faces[b].Vertices;
            for(int i=0;i<av.Count;i++)for(int j=0;j<bv.Count;j++)
            {
                var p=av[i];var q=av[(i+1)%av.Count];
                var r=bv[j];var s=bv[(j+1)%bv.Count];
                if(!Overlap(p.UV,q.UV,r.UV,s.UV,out float lo,out float hi))continue;
                var u=Vector2.Lerp(p.UV,q.UV,lo);var v=Vector2.Lerp(p.UV,q.UV,hi);
                var e=s.UV-r.UV;
                var seam=new Seam{A=a,B=b,U=u,V=v,
                    P=Vector3.Lerp(p.Position,q.Position,lo),
                    Q=Vector3.Lerp(p.Position,q.Position,hi),
                    R=Vector3.Lerp(r.Position,s.Position,Vector2.Dot(u-r.UV,e)/e.sqrMagnitude),
                    S=Vector3.Lerp(r.Position,s.Position,Vector2.Dot(v-r.UV,e)/e.sqrMagnitude)};
                seam.Crease=Vector3.Dot(model.Faces[a].Normal,model.Faces[b].Normal)<.99999f;
                if(!seam.Crease&&marks!=null)
                    foreach(var mark in marks)
                        if(Overlap(u,v,new Vector2(mark.x,mark.y),new Vector2(mark.z,mark.w),out _,out _))
                        {seam.Crease=true;break;}
                Seams.Add(seam);Neighbors[a].Add(seam);Neighbors[b].Add(seam);
                if(seam.Crease)
                {
                    Edges.Add(new Edge{Face=a,A=seam.P,B=seam.Q,U=u,V=v,Crease=true});
                    Edges.Add(new Edge{Face=b,A=seam.R,B=seam.S,U=u,V=v,Crease=true});
                }
            }
        }
    }

    internal static bool Boundary(Vector2 a,Vector2 b)
    {
        for(int k=0;k<2;k++)for(int e=0;e<2;e++)
            if(Mathf.Abs(a[k]-e)<E&&Mathf.Abs(b[k]-e)<E)return true;
        return false;
    }
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    static bool Overlap(Vector2 p,Vector2 q,Vector2 r,Vector2 s,out float lo,out float hi)
    {
        lo=hi=0;
        var d=q-p;float len=d.magnitude;
        if(len<E||(s-r).sqrMagnitude<E*E)return false;
        d/=len;var u=r-p;var v=s-p;
        if(Mathf.Abs(Cross(d,u))>E||Mathf.Abs(Cross(d,v))>E)return false;
        float a=Mathf.Max(0,Mathf.Min(Vector2.Dot(u,d),Vector2.Dot(v,d)));
        float b=Mathf.Min(len,Mathf.Max(Vector2.Dot(u,d),Vector2.Dot(v,d)));
        if(b-a<=E)return false;
        lo=a/len;hi=b/len;return true;
    }
    internal static Vector3 Center(PaperModel.Face f)
    {
        Vector3 p=Vector3.zero;foreach(var v in f.Vertices)p+=v.Position;
        return p/f.Vertices.Count;
    }
    internal static float SegmentDistanceSq(Vector3 p,Vector3 a,Vector3 b)
    {
        var d=b-a;float t=d.sqrMagnitude>E*E?Mathf.Clamp01(Vector3.Dot(p-a,d)/d.sqrMagnitude):0;
        return (p-a-d*t).sqrMagnitude;
    }
    internal static float MaterialDistanceSq(Vector2 p,Vector2 a,Vector2 b)
    {
        var d=b-a;float t=d.sqrMagnitude>E*E?Mathf.Clamp01(Vector2.Dot(p-a,d)/d.sqrMagnitude):0;
        return (p-a-d*t).sqrMagnitude;
    }
    // Smooth fragments of one physical panel. An intentionally recorded
    // crease that has been opened to zero degrees still separates panels.
    internal HashSet<int> Panel(int seed)
    {
        var set=new HashSet<int>{seed};var queue=new Queue<int>();queue.Enqueue(seed);
        while(queue.Count>0)
        {
            int i=queue.Dequeue();
            foreach(var s in Neighbors[i])
            {
                int j=s.Other(i);
                if(!s.Crease&&set.Add(j))queue.Enqueue(j);
            }
        }
        return set;
    }
}
