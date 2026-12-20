using System.Collections.Generic;
using UnityEngine;

// A directly manipulated existing material hinge. We never move a polygon
// independently from off-axis connections: cut the adjacency graph only
// along the chosen hinge and carry the entire connected component.
internal static class PaperHingeSolver
{
    internal sealed class Plan
    {
        internal PaperModel Source;
        internal HashSet<int> Moving;
        internal int Seed,MovingFace,FixedFace;
        internal Vector3 Origin,End,Axis;
        internal float InitialAngle,Sign;
        internal float Priority;
    }

    internal static List<Plan> Candidates(PaperTopology topology,PaperPicker.Hit hit,Vector3 cameraLocal)
    {
        var result=new List<Plan>();
        if(!hit.Valid||hit.Face<0||hit.Face>=topology.Model.Faces.Count)return result;
        var panel=topology.Panel(hit.Face);
        foreach(var seam in topology.Seams)
        {
            if(!seam.Crease||panel.Contains(seam.A)==panel.Contains(seam.B))continue;
            int movingFace=panel.Contains(seam.A)?seam.A:seam.B;
            int fixedFace=seam.Other(movingFace);
            var axis=(seam.Q-seam.P).normalized;
            if(axis.sqrMagnitude<.99f)continue;
            // Each truly collinear hinge is offered once, even if a later
            // fold subdivided it into many material intervals.
            bool duplicate=false;
            foreach(var p in result)
                if(seam.OnAxis(p.Origin,p.Axis)){duplicate=true;break;}
            if(duplicate)continue;
            var moving=Component(topology,hit.Face,seam.P,axis);
            if(moving.Count==topology.Model.Faces.Count||moving.Contains(fixedFace))continue;
            var a=topology.Model.Faces[movingFace];
            var b=topology.Model.Faces[fixedFace];
            float angle=Vector3.Angle(b.Normal,a.Normal);
            float sign=FoldSign(a,b,seam.P,axis,angle,cameraLocal);
            float priority=PaperTopology.SegmentDistanceSq(hit.Point,seam.P,seam.Q);
            if(hit.Type==PaperPicker.Kind.Corner&&
                PaperTopology.MaterialDistanceSq(hit.UV,seam.U,seam.V)<=1e-9f)priority-=10000f;
            if(hit.Type==PaperPicker.Kind.Edge&&hit.Crease&&
                PaperTopology.MaterialDistanceSq(hit.UV,seam.U,seam.V)<=1e-9f)priority-=10000f;
            // Prefer a small flap on ties rather than a giant connected body.
            priority+=moving.Count*1e-7f;
            var p0=seam.P;var p1=seam.Q;
            float lo=0,hi=(p1-p0).magnitude;
            foreach(var s in topology.Seams)
                if(s.Crease&&moving.Contains(s.A)!=moving.Contains(s.B)&&s.OnAxis(p0,axis))
                {
                    float x=Vector3.Dot(s.P-p0,axis),y=Vector3.Dot(s.Q-p0,axis);
                    lo=Mathf.Min(lo,Mathf.Min(x,y));hi=Mathf.Max(hi,Mathf.Max(x,y));
                }
            result.Add(new Plan{Source=topology.Model,Moving=moving,Seed=hit.Face,
                MovingFace=movingFace,FixedFace=fixedFace,Origin=p0+axis*lo,End=p0+axis*hi,
                Axis=axis,InitialAngle=angle,Sign=sign,Priority=priority});
        }
        result.Sort((a,b)=>a.Priority.CompareTo(b.Priority));
        return result;
    }

    // Build an exact hinge with the component opposite an explicitly
    // anchored face. Used for coordinated corner manipulation.
    internal static Plan FromAnchor(PaperTopology topology,PaperTopology.Seam seam,int anchor,Vector3 cameraLocal)
    {
        var axis=(seam.Q-seam.P).normalized;
        if(axis.sqrMagnitude<.99f)return null;
        var a=Component(topology,seam.A,seam.P,axis);
        if(a.Contains(seam.B))return null;
        int movingFace=seam.A,fixedFace=seam.B;
        if(a.Contains(anchor))
        {
            a=Component(topology,seam.B,seam.P,axis);
            movingFace=seam.B;fixedFace=seam.A;
        }
        // If both sides are disconnected from anchor after cutting several
        // coincident hinges, choose neither: the motion is underdetermined.
        if(a.Contains(anchor)||a.Contains(fixedFace)||
           !Component(topology,fixedFace,seam.P,axis).Contains(anchor))return null;
        var mf=topology.Model.Faces[movingFace];var ff=topology.Model.Faces[fixedFace];
        float angle=Vector3.Angle(ff.Normal,mf.Normal);
        return new Plan{Source=topology.Model,Moving=a,Seed=movingFace,MovingFace=movingFace,
            FixedFace=fixedFace,Origin=seam.P,End=seam.Q,Axis=axis,InitialAngle=angle,
            Sign=FoldSign(mf,ff,seam.P,axis,angle,cameraLocal)};
    }

    internal static HashSet<int> Component(PaperTopology topology,int seed,Vector3 origin,Vector3 axis)
    {
        var set=new HashSet<int>{seed};var q=new Queue<int>();q.Enqueue(seed);
        while(q.Count>0)
        {
            int i=q.Dequeue();
            foreach(var s in topology.Neighbors[i])
            {
                if(s.OnAxis(origin,axis))continue;
                int j=s.Other(i);
                if(set.Add(j))q.Enqueue(j);
            }
        }
        return set;
    }

    internal static float FoldSign(PaperModel.Face a,PaperModel.Face b,Vector3 origin,Vector3 axis,
        float angle,Vector3 cameraLocal)
    {
        if(angle>.05f&&angle<179.95f)
            return Mathf.Sign(Vector3.Dot(Vector3.Cross(b.Normal,a.Normal),axis));
        var center=PaperTopology.Center(a);
        var velocity=Vector3.Cross(axis,center-origin);
        // Flat fold: choose opening away from the adjacent stacked face.
        // At zero degrees choose a new fold toward the camera.
        Vector3 side=cameraLocal-center;
        if(angle>=179.95f)
        {
            float h=Vector3.Dot(a.VisualOffset-b.VisualOffset,b.Normal);
            if(Mathf.Abs(h)>PaperModel.Epsilon)side=b.Normal*Mathf.Sign(h);
            return -Mathf.Sign(Vector3.Dot(velocity,side));
        }
        return Mathf.Sign(Vector3.Dot(velocity,side));
    }

    internal static bool TryAngle(Plan plan,float desired,out PaperModel result)
    {
        result=plan.Source;
        desired=Mathf.Clamp(desired,0,180);
        float delta=(desired-plan.InitialAngle)*plan.Sign;
        if(Mathf.Abs(delta)<.01f)return true;
        var raw=new List<PaperModel.Face>(plan.Source.Faces);
        // Swept zero-thickness tests allow planar contact; check the initial
        // rendered stack as well, so opening never starts through a layer.
        if(BlockedAtStart(raw,plan.Moving,plan.Origin,plan.Axis,delta,plan.Source.LayerSpacing))return false;
        if(PaperIntersection.Blocks(raw,plan.Moving,plan.Origin,plan.Axis,delta))return false;
        var rotated=new List<PaperModel.Face>(raw);
        var q=Quaternion.AngleAxis(delta,plan.Axis);
        foreach(int i in plan.Moving)rotated[i]=raw[i].Rotate(plan.Origin,q);
        if(!SpaceEndpoint(plan,raw,rotated,delta))return false;
        var candidate=new PaperModel(rotated,plan.Source.LayerSpacing);
        if(!FoldSolver.SeamsIntact(candidate))return false;
        if(Mathf.Abs(candidate.Area()-plan.Source.Area())>Mathf.Max(.00002f,plan.Source.Area()*.0001f))return false;
        result=candidate;return true;
    }
    static bool Coplanar(PaperModel.Face a,PaperModel.Face b)
    {
        if(Mathf.Abs(Vector3.Dot(a.Normal,b.Normal))<=.99999f)return false;
        foreach(var v in b.Vertices)
            if(Mathf.Abs(Vector3.Dot(v.Position-a.Vertices[0].Position,a.Normal))>PaperTopology.Join)return false;
        return true;
    }
    static bool Overlap(PaperModel.Face a,PaperModel.Face b)
        => FoldSolver.OverlapOnPlane(a,b,a.Normal)&&FoldSolver.OverlapOnPlane(b,a,a.Normal);
    static bool BlockedAtStart(List<PaperModel.Face> raw,HashSet<int> moving,Vector3 origin,Vector3 axis,float angle,float spacing)
    {
        foreach(int i in moving)
        {
            var a=raw[i];var n=a.Normal;
            var velocity=Vector3.Cross(axis,PaperTopology.Center(a)-origin)*Mathf.Sign(angle);
            float v=Vector3.Dot(velocity,n);
            if(Mathf.Abs(v)<PaperModel.Epsilon)continue;
            for(int j=0;j<raw.Count;j++)
            {
                if(moving.Contains(j))continue;var b=raw[j];
                if(!Coplanar(a,b))continue;
                float h=Vector3.Dot(b.VisualOffset-a.VisualOffset,n);
                if(v*h>0&&Mathf.Abs(h)>Mathf.Max(PaperModel.Epsilon,spacing*.2f)&&Overlap(a,b))return true;
            }
        }
        return false;
    }

    // At a flat endpoint the moving and fixed mathematical faces may
    // coincide. Preserve stack order by keeping the arriving component
    // on the side from which it actually approached the fixed surface.
    static bool SpaceEndpoint(Plan plan,List<PaperModel.Face> raw,List<PaperModel.Face> rotated,float delta)
    {
        var visited=new HashSet<int>();
        var before=Quaternion.AngleAxis(delta-Mathf.Sign(delta)*Mathf.Min(.5f,Mathf.Abs(delta)*.5f),plan.Axis);
        float spacing=plan.Source.LayerSpacing;
        foreach(int i in plan.Moving)
        {
            if(!visited.Add(i))continue;
            var group=new List<int>{i};var a=rotated[i];var n=a.Normal;
            foreach(int k in plan.Moving)
                if(k!=i&&!visited.Contains(k)&&Coplanar(a,rotated[k])){visited.Add(k);group.Add(k);}
            float lo=float.NegativeInfinity,hi=float.PositiveInfinity,wanted=0;
            foreach(int k in group)
            {
                var m=rotated[k];float mh=Vector3.Dot(m.VisualOffset,n);
                for(int j=0;j<rotated.Count;j++)
                {
                    if(plan.Moving.Contains(j))continue;var f=rotated[j];
                    if(!Coplanar(m,f))continue;
                    float fh=Vector3.Dot(f.VisualOffset,n);
                    if(k==plan.MovingFace&&j==plan.FixedFace&&Vector3.Dot(m.Normal,f.Normal)>.99999f)
                        wanted=fh-mh;
                    if(!Overlap(m,f))continue;
                    Vector3 old=plan.Origin+before*(PaperTopology.Center(raw[k])-plan.Origin);
                    float approach=Vector3.Dot(old-f.Vertices[0].Position,n);
                    if(Mathf.Abs(approach)<PaperModel.Epsilon)
                        approach=Vector3.Dot(raw[k].VisualOffset-f.VisualOffset,n);
                    if(approach>=0)lo=Mathf.Max(lo,fh+spacing-mh);
                    else hi=Mathf.Min(hi,fh-spacing-mh);
                }
            }
            if(lo>hi+PaperModel.Epsilon)return false;
            float shift=Mathf.Clamp(wanted,lo,hi);
            if(Mathf.Abs(shift)>1e-8f)
                foreach(int k in group)rotated[k]=rotated[k].WithOffset(rotated[k].VisualOffset+n*shift);
        }
        return true;
    }
}
