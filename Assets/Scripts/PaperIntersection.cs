using System.Collections.Generic;
using UnityEngine;

// Discrete swept test of zero-thickness convex panels. Coplanar contact is allowed.
public static class PaperIntersection
{
    const float E = 0.00002f;
    public static bool Blocks(List<PaperModel.Face> faces, HashSet<int> moving, Vector3 origin, Vector3 axis, float angle)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt(Mathf.Abs(angle)/6f));
        for(int k=1;k<=steps;k++)
        {
            var q=Quaternion.AngleAxis(angle*k/steps,axis);
            foreach(int i in moving)
            {
                var a=faces[i].Rotate(origin,q);
                for(int j=0;j<faces.Count;j++)
                    if(!moving.Contains(j) && Crosses(a,faces[j])) return true;
            }
        }
        return false;
    }
    // Ordinary folds: test the entire angular interval, not just poses six
    // degrees apart. Contacts can change only at vertex/plane or edge/edge
    // events. Between consecutive events the intersection topology is fixed.
    // This also catches a flap sweeping through a coplanar opposite flap.
    internal static bool BlocksFold(List<PaperModel.Face> faces, HashSet<int> moving,
        Vector3 origin, Vector3 axis, float angle)
    {
        if (Mathf.Abs(angle)<.001f) return false;
        axis=axis.normalized*Mathf.Sign(angle);
        float end=Mathf.Abs(angle)*Mathf.Deg2Rad;
        var events=new List<float>(64);
        foreach(int i in moving)
        {
            var a=faces[i];
            // Bounding cylinder of the moving polygon around the fold axis.
            float amin=float.PositiveInfinity,amax=float.NegativeInfinity,rad=0;
            foreach(var p in a.Vertices)
            {
                var v=p.Position-origin;float h=Vector3.Dot(v,axis);
                amin=Mathf.Min(amin,h);amax=Mathf.Max(amax,h);
                rad=Mathf.Max(rad,(v-axis*h).sqrMagnitude);
            }
            SweepBounds(a,origin,axis,end,out var sweepMin,out var sweepMax);
            for(int j=0;j<faces.Count;j++)
            {
                if(moving.Contains(j))continue;var b=faces[j];
                if(!OverlapsBounds(b,sweepMin,sweepMax))continue;
                float bmin=float.PositiveInfinity,bmax=float.NegativeInfinity;
                foreach(var p in b.Vertices)
                {float h=Vector3.Dot(p.Position-origin,axis);bmin=Mathf.Min(bmin,h);bmax=Mathf.Max(bmax,h);}
                if(amax<bmin-E||bmax<amin-E)continue;
                // A fixed polygon entirely outside the swept radius cannot
                // meet the moving one. Use the infinite plane as a safe bound.
                if(Mathf.Abs(Vector3.Dot(b.Normal,axis))<1e-5f &&
                    Mathf.Abs(Vector3.Dot(b.Normal,b.Vertices[0].Position-origin))>Mathf.Sqrt(rad)+E)continue;
                // The common case: both panels contain the hinge line.
                // They can intersect only along that line or at a coplanar
                // angle; no need to allocate dozens of temporary poses.
                if(ContainsAxis(a,origin,axis)&&ContainsAxis(b,origin,axis)&&
                    (OneSide(a,origin,axis)||OneSide(b,origin,axis)))
                {
                    float t=Vector3.SignedAngle(a.Normal,b.Normal,axis)*Mathf.Deg2Rad;
                    t-=Mathf.Floor(t/Mathf.PI)*Mathf.PI;
                    if(t>.001f&&t<end-.001f&&CoplanarOverlap(a.Rotate(origin,Quaternion.AngleAxis(t*Mathf.Rad2Deg,axis)),b))return true;
                    continue;
                }
                events.Clear();events.Add(0);events.Add(end);
                var pa=a.Vertices[0].Position-origin;
                var pb=b.Vertices[0].Position-origin;
                foreach(var p in a.Vertices)
                    AddEvents(p.Position-origin,b.Normal,-Vector3.Dot(b.Normal,pb),axis,end,events);
                foreach(var p in b.Vertices)
                    AddEvents(a.Normal,p.Position-origin,-Vector3.Dot(a.Normal,pa),axis,end,events);
                for(int u=0;u<a.Vertices.Count;u++)
                {
                    var p=a.Vertices[u].Position-origin;
                    var d=a.Vertices[(u+1)%a.Vertices.Count].Position-origin-p;
                    for(int v=0;v<b.Vertices.Count;v++)
                    {
                        var r=b.Vertices[v].Position-origin;
                        var e=b.Vertices[(v+1)%b.Vertices.Count].Position-origin-r;
                        // (r-Rp) dot (Rd cross e) is A cos(t)+B sin(t)+C.
                        Coefficients(d,Vector3.Cross(e,r),axis,out float x,out float y,out float z);
                        Coefficients(Vector3.Cross(p,d),e,axis,out float x2,out float y2,out float z2);
                        Roots(x-x2,y-y2,z-z2,end,events);
                    }
                }
                events.Sort();
                float previous=0;
                for(int k=1;k<events.Count;k++)
                {
                    float t=events[k];
                    if(t-previous<1e-6f)continue;
                    if(InteriorCrosses(a.Rotate(origin,Quaternion.AngleAxis((previous+t)*.5f*Mathf.Rad2Deg,axis)),b))return true;
                    // A true coplanar overlap at an intermediate angle is a
                    // collision even when neither side has a transverse hit.
                    // The initial and final flat stacking poses are legal.
                    if(t<end-.001f&&t>.001f)
                    {
                        var at=a.Rotate(origin,Quaternion.AngleAxis(t*Mathf.Rad2Deg,axis));
                        if(CoplanarOverlap(at,b))return true;
                    }
                    previous=t;
                }
                if(InteriorCrosses(a.Rotate(origin,Quaternion.AngleAxis(end*Mathf.Rad2Deg,axis)),b))return true;
            }
        }
        return false;
    }

    private static bool ContainsAxis(PaperModel.Face f,Vector3 origin,Vector3 axis)
        => Mathf.Abs(Vector3.Dot(f.Normal,axis))<1e-5f&&
           Mathf.Abs(Vector3.Dot(f.Normal,origin-f.Vertices[0].Position))<E;
    private static bool OneSide(PaperModel.Face f,Vector3 origin,Vector3 axis)
    {
        var side=Vector3.Cross(axis,f.Normal);bool pos=false,neg=false;
        foreach(var v in f.Vertices)
        {float d=Vector3.Dot(v.Position-origin,side);pos|=d>E;neg|=d< -E;}
        return !pos||!neg;
    }
    private static void SweepBounds(PaperModel.Face f,Vector3 origin,Vector3 axis,float end,out Vector3 lo,out Vector3 hi)
    {
        lo=Vector3.one*float.PositiveInfinity;hi=Vector3.one*float.NegativeInfinity;
        foreach(var p in f.Vertices)
        {
            var v=p.Position-origin;var c=origin+axis*Vector3.Dot(axis,v);
            var u=v-axis*Vector3.Dot(axis,v);var w=Vector3.Cross(axis,v);
            for(int k=0;k<3;k++)
            {
                float x=c[k]+u[k],y=c[k]+u[k]*Mathf.Cos(end)+w[k]*Mathf.Sin(end);
                float min=Mathf.Min(x,y),max=Mathf.Max(x,y);
                float t=Mathf.Atan2(w[k],u[k]);
                for(int l=-1;l<=2;l++)
                {
                    float q=t+l*Mathf.PI;if(q<=0||q>=end)continue;
                    float z=c[k]+u[k]*Mathf.Cos(q)+w[k]*Mathf.Sin(q);
                    min=Mathf.Min(min,z);max=Mathf.Max(max,z);
                }
                lo[k]=Mathf.Min(lo[k],min-E);hi[k]=Mathf.Max(hi[k],max+E);
            }
        }
    }
    private static bool OverlapsBounds(PaperModel.Face f,Vector3 lo,Vector3 hi)
    {
        var min=Vector3.one*float.PositiveInfinity;var max=Vector3.one*float.NegativeInfinity;
        foreach(var p in f.Vertices){min=Vector3.Min(min,p.Position);max=Vector3.Max(max,p.Position);}
        return min.x<=hi.x&&max.x>=lo.x&&min.y<=hi.y&&max.y>=lo.y&&min.z<=hi.z&&max.z>=lo.z;
    }

    private static void Coefficients(Vector3 rotating,Vector3 fixedVector,Vector3 axis,
        out float a,out float b,out float c)
    {
        var parallel=axis*Vector3.Dot(axis,rotating);
        a=Vector3.Dot(fixedVector,rotating-parallel);
        b=Vector3.Dot(fixedVector,Vector3.Cross(axis,rotating));
        c=Vector3.Dot(fixedVector,parallel);
    }
    private static void AddEvents(Vector3 rotating,Vector3 fixedVector,float constant,Vector3 axis,float end,List<float> events)
    {
        Coefficients(rotating,fixedVector,axis,out float a,out float b,out float c);
        Roots(a,b,c+constant,end,events);
    }
    private static void Roots(float a,float b,float c,float end,List<float> events)
    {
        float radius=Mathf.Sqrt(a*a+b*b);
        if(radius<1e-10f||Mathf.Abs(c)>radius+1e-7f)return;
        float phase=Mathf.Atan2(b,a),d=Mathf.Acos(Mathf.Clamp(-c/radius,-1,1));
        float turn=2*Mathf.PI;
        for(int sign=-1;sign<=1;sign+=2)
        {
            float t=phase+sign*d;t-=Mathf.Floor(t/turn)*turn;
            if(t>1e-6f&&t<end-1e-6f)events.Add(t);
        }
    }
    // Both polygon interiors must overlap along the intersection line.
    // Unlike the old vertex-on-edge test this handles endpoints which lie
    // on the boundaries of BOTH faces. A shared fold edge is still legal.
    private static bool InteriorCrosses(PaperModel.Face a,PaperModel.Face b)
    {
        var direction=Vector3.Cross(a.Normal,b.Normal);
        if(direction.sqrMagnitude<1e-10f)return false;
        direction.Normalize();
        if(!Slice(a,b,direction,out float alo,out float ahi) ||
           !Slice(b,a,direction,out float blo,out float bhi))return false;
        return Mathf.Min(ahi,bhi)-Mathf.Max(alo,blo)>E;
    }
    private static bool Slice(PaperModel.Face a,PaperModel.Face plane,Vector3 direction,out float lo,out float hi)
    {
        lo=float.PositiveInfinity;hi=float.NegativeInfinity;
        var n=plane.Normal;var o=plane.Vertices[0].Position;
        bool positive=false,negative=false;
        for(int i=0;i<a.Vertices.Count;i++)
        {
            var p=a.Vertices[i].Position;var q=a.Vertices[(i+1)%a.Vertices.Count].Position;
            float d=Vector3.Dot(p-o,n),e=Vector3.Dot(q-o,n);
            positive|=d>E;negative|=d< -E;
            if(Mathf.Abs(d)<=E)
            {float x=Vector3.Dot(p,direction);lo=Mathf.Min(lo,x);hi=Mathf.Max(hi,x);}
            if((d>E&&e< -E)||(d< -E&&e>E))
            {float x=Vector3.Dot(Vector3.Lerp(p,q,d/(d-e)),direction);lo=Mathf.Min(lo,x);hi=Mathf.Max(hi,x);}
        }
        return positive&&negative&&hi-lo>E;
    }
    private static bool CoplanarOverlap(PaperModel.Face a,PaperModel.Face b)
    {
        if(Vector3.Cross(a.Normal,b.Normal).sqrMagnitude>1e-10f)return false;
        foreach(var p in a.Vertices)
            if(Mathf.Abs(Vector3.Dot(p.Position-b.Vertices[0].Position,b.Normal))>E)return false;
        return FoldSolver.OverlapOnPlane(a,b,b.Normal)&&FoldSolver.OverlapOnPlane(b,a,b.Normal);
    }
    internal static bool Crosses(PaperModel.Face a, PaperModel.Face b)
    {
        if(Vector3.Cross(a.Normal,b.Normal).sqrMagnitude<1e-8f) return false;
        return Edges(a,b)||Edges(b,a);
    }
    static bool Edges(PaperModel.Face a, PaperModel.Face b)
    {
        var n=b.Normal; var o=b.Vertices[0].Position;
        for(int i=0;i<a.Vertices.Count;i++)
        {
            var p=a.Vertices[i].Position; var q=a.Vertices[(i+1)%a.Vertices.Count].Position;
            float d=Vector3.Dot(p-o,n), e=Vector3.Dot(q-o,n);
            // Include a vertex touching the interior of another panel, but
            // allow shared hinge edges and coplanar contact.
            if (Mathf.Abs(d)<=E && Mathf.Abs(e)<=E) continue;
            if ((d>E && e>E)||(d< -E && e< -E)) continue;
            if (Mathf.Abs(d-e)<1e-10f) continue;
            var hit=Vector3.Lerp(p,q,d/(d-e)); bool inside=true;
            for(int j=0;j<b.Vertices.Count;j++)
            {
                var x=b.Vertices[j].Position; var y=b.Vertices[(j+1)%b.Vertices.Count].Position;
                if(Vector3.Dot(Vector3.Cross((y-x).normalized,hit-x),n)<=E){inside=false;break;}
            }
            if(inside) return true;
        }
        return false;
    }
}
