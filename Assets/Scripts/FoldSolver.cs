using System.Collections.Generic;
using UnityEngine;

public static class FoldSolver
{
    // Clip convex faces against a plane. Both outputs preserve winding and UV.
    public static void Split(PaperModel.Face face, Vector3 origin, Vector3 normal, out PaperModel.Face positive, out PaperModel.Face negative)
    {
        var p=new List<PaperModel.Vertex>(); var n=new List<PaperModel.Vertex>();
        bool hasP=false,hasN=false;
        foreach(var v in face.Vertices){float d=Vector3.Dot(v.Position-origin,normal);hasP|=d>PaperModel.Epsilon;hasN|=d< -PaperModel.Epsilon;}
        if(!hasN){positive=face;negative=null;return;}
        if(!hasP){positive=null;negative=face;return;}
        for(int i=0;i<face.Vertices.Count;i++)
        {
            var a=face.Vertices[i];var b=face.Vertices[(i+1)%face.Vertices.Count];
            float da=Vector3.Dot(a.Position-origin,normal),db=Vector3.Dot(b.Position-origin,normal);
            if(da>=-PaperModel.Epsilon)p.Add(a); if(da<=PaperModel.Epsilon)n.Add(a);
            if((da>PaperModel.Epsilon && db< -PaperModel.Epsilon)||(da< -PaperModel.Epsilon && db>PaperModel.Epsilon))
            {var v=PaperModel.Vertex.Lerp(a,b,da/(da-db));p.Add(v);n.Add(v);}
        }
        positive=Clean(p)?.WithOffset(face.VisualOffset);negative=Clean(n)?.WithOffset(face.VisualOffset);
    }
    private static PaperModel.Face Clean(List<PaperModel.Vertex> v)
    {
        bool changed=true;
        while(changed && v.Count>=3){changed=false;for(int i=0;i<v.Count;i++){
            Vector3 a=v[i].Position-v[(i+v.Count-1)%v.Count].Position,b=v[(i+1)%v.Count].Position-v[i].Position;
            if(a.magnitude<PaperModel.Epsilon || b.magnitude<PaperModel.Epsilon || Vector3.Cross(a.normalized,b.normalized).magnitude<PaperModel.Epsilon){v.RemoveAt(i);changed=true;break;}
        }}
        return v.Count>=3?new PaperModel.Face(v):null;
    }
    // Stage 2: one planar sheet only. Reject noncoplanar states rather than tearing them.
    public static bool TryPlanarFold(PaperModel model, Vector3 origin, Vector3 axis, Vector3 movingSide, float degrees, out PaperModel result)
    {
        result=model;
        if(axis.sqrMagnitude<1e-10f || movingSide.sqrMagnitude<1e-10f || model.Faces.Count==0)return false;
        axis.Normalize(); var normal=model.Faces[0].Normal;
        if(Mathf.Abs(Vector3.Dot(axis,normal))>PaperModel.Epsilon)return false;
        var side=Vector3.Cross(normal,axis).normalized;
        if(Vector3.Dot(side,movingSide)<0)side=-side;
        var anchor=model.Faces[0].Vertices[0].Position;
        if(Mathf.Abs(Vector3.Dot(origin-anchor,normal))>PaperModel.Epsilon)return false;
        foreach(var f in model.Faces)foreach(var v in f.Vertices)if(Mathf.Abs(Vector3.Dot(v.Position-anchor,normal))>PaperModel.Epsilon)return false;
        var fixedFaces=new List<PaperModel.Face>();var moving=new List<PaperModel.Face>();
        foreach(var f in model.Faces){Split(f,origin,side,out var p,out var n);if(p!=null)moving.Add(p);if(n!=null)fixedFaces.Add(n);}
        if(moving.Count==0||fixedFaces.Count==0)return false;
        var rotation=Quaternion.AngleAxis(degrees,axis);
        foreach(var f in moving)fixedFaces.Add(f.Rotate(origin,rotation));
        var candidate=new PaperModel(fixedFaces);
        if(Mathf.Abs(candidate.Area()-model.Area())>Mathf.Max(0.00001f,model.Area()*0.0001f))return false;
        result=candidate;return true;
    }
    // Split only faces whose plane contains the hinge. Other faces travel rigidly
    // with their material-connected component. Never rotate across an off-axis seam.
    public static bool TryConnectedFold(PaperModel model, int seed, Vector3 grab,
        Vector3 origin, Vector3 axis, Vector3 side, float degrees, bool allLayers,
        out PaperModel result)
    {
        return SolveConnected(model,seed,grab,origin,axis,side,degrees,allLayers,null,out result,out _);
    }
    internal static bool TryConnectedFold(PaperModel model,int seed,Vector3 grab,
        Vector3 origin,Vector3 axis,Vector3 side,float degrees,bool allLayers,
        out PaperModel result,out bool blocked)
        => SolveConnected(model,seed,grab,origin,axis,side,degrees,allLayers,null,out result,out blocked);
    // Only the commit path asks for material crease intervals. Preview uses
    // the same solver without constructing the extra adjacency graph.
    internal static bool TryConnectedFoldMarked(PaperModel model,int seed,Vector3 grab,
        Vector3 origin,Vector3 axis,Vector3 side,float degrees,bool allLayers,
        out PaperModel result,out List<Vector4> created)
    {
        created=new List<Vector4>();
        return SolveConnected(model,seed,grab,origin,axis,side,degrees,allLayers,created,out result,out _);
    }
    private static bool SolveConnected(PaperModel model,int seed,Vector3 grab,
        Vector3 origin,Vector3 axis,Vector3 side,float degrees,bool allLayers,List<Vector4> created,
        out PaperModel result,out bool blocked)
    {
        // Preserve the proven flat/parallel fold path. Only if it fails,
        // try extra faces that actually contain the very same 3D hinge.
        if(TryConnectedFoldInternal(model,seed,grab,origin,axis,side,degrees,allLayers,false,created,out result,out blocked))return true;
        if(blocked)return false;
        bool tilted=false;
        if(seed>=0&&seed<model.Faces.Count)
        {
            var n=model.Faces[seed].Normal;
            foreach(var f in model.Faces)
                if(Mathf.Abs(Vector3.Dot(f.Normal,n))<.99999f&&
                   Mathf.Abs(Vector3.Dot(f.Normal,axis.normalized))<1e-5f&&
                   Mathf.Abs(Vector3.Dot(f.Normal,origin-f.Vertices[0].Position))<1e-5f)
                {tilted=true;break;}
        }
        return tilted&&TryConnectedFoldInternal(model,seed,grab,origin,axis,side,degrees,allLayers,true,created,out result,out blocked);
    }

    private static bool TryConnectedFoldInternal(PaperModel model,int seed,Vector3 grab,
        Vector3 origin,Vector3 axis,Vector3 side,float degrees,bool allLayers,bool tilted,List<Vector4> created,
        out PaperModel result,out bool blocked)
    {
        blocked=false;result=model;
        if(seed<0 || seed>=model.Faces.Count || axis.sqrMagnitude<1e-10f || side.sqrMagnitude<1e-10f) return false;
        axis.Normalize(); side.Normalize();
        var pieces=new List<PaperModel.Face>(); var seeds=new List<int>();
        var stationary=new HashSet<int>();
        var reference=model.Faces[seed];
        var ranges=new List<int>();
        for(int i=0;i<model.Faces.Count;i++)
        {
            ranges.Add(pieces.Count);
            var f=model.Faces[i]; var normal=f.Normal;
            bool hinge=Mathf.Abs(Vector3.Dot(normal,axis))<1e-5f && Mathf.Abs(Vector3.Dot(normal,origin-f.Vertices[0].Position))<1e-5f;
            bool parallel=Mathf.Abs(Vector3.Dot(normal,reference.Normal))>0.99999f;
            if(hinge && (parallel||tilted))
            {
                // In the fallback, a tilted panel may split along the same
                // axis. Its positive/negative fragments are not forced;
                // material connectivity decides which one follows the tip.
                Vector3 cut=parallel?side:Vector3.Cross(axis,normal).normalized;
                if(Vector3.Dot(cut,side)<0)cut=-cut;
                Split(f,origin,cut,out var pos,out var neg);
                if(pos!=null){if(parallel&&(i==seed || allLayers)) seeds.Add(pieces.Count); pieces.Add(pos);}
                if(neg!=null){if(parallel)stationary.Add(pieces.Count); pieces.Add(neg);}
            }
            else pieces.Add(f);
        }
        ranges.Add(pieces.Count);
        if(seeds.Count==0 || stationary.Count==0) return false;
        var moving=new HashSet<int>(seeds); var queue=new Queue<int>(seeds);
        Vector3 lift=Vector3.Cross(axis,side).normalized * Mathf.Sign(degrees);
        // Shift may lift layers enclosed *behind* the selected outer skin.
        // A separate flap above the grabbed skin is a blocker, not cargo.
        // This keeps true nested wings/fox pockets working without pulling
        // neighbouring exposed ears or the other half of a closed model.
        float skin=Vector3.Dot(reference.VisualOffset,lift);
        float stackTolerance=Mathf.Max(PaperModel.Epsilon,model.LayerSpacing*.25f);
        while(queue.Count>0)
        {
            int a=queue.Dequeue();
            for(int b=0;b<pieces.Count;b++)
            {
                if(a==b || moving.Contains(b)) continue;
                bool sewn=OffAxisSeam(pieces[a],pieces[b],origin,axis);
                if(!sewn)
                {
                    if(!CarriedLayer(pieces[a],pieces[b],lift,model.LayerSpacing))continue;
                    if(!allLayers&&Vector3.Dot(pieces[b].VisualOffset,lift)>skin+stackTolerance)continue;
                }
                if(stationary.Contains(b)) {if(!sewn)blocked=true;return false;}
                moving.Add(b); queue.Enqueue(b);
            }
        }
        if(moving.Count==pieces.Count) return false;
        if(Mathf.Abs(degrees)>.001f)
        {
            // Do not allow the remaining stationary layer to be crossed at
            // the start merely because mathematical paper has no thickness.
            if(!allLayers)
                foreach(int i in moving)for(int j=0;j<pieces.Count;j++)
                    if(!moving.Contains(j)&&CarriedLayer(pieces[i],pieces[j],lift,model.LayerSpacing)){blocked=true;return false;}
            if(PaperIntersection.BlocksFold(pieces,moving,origin,axis,degrees)){blocked=true;return false;}
        }
        var rotation=Quaternion.AngleAxis(degrees,axis);
        // Keep the mathematical hinge exact; offsets are exclusively visual.
        float spacing=model.LayerSpacing;
        float shift=0f;
        if(Mathf.Abs(degrees)>179.99f)
        {
            float top=float.NegativeInfinity, bottom=float.PositiveInfinity;
            for(int i=0;i<pieces.Count;i++)
            {
                var f=pieces[i];
                if(Mathf.Abs(Vector3.Dot(f.Normal,lift))<.9999f || Mathf.Abs(Vector3.Dot(f.Vertices[0].Position-origin,lift))>PaperModel.Epsilon) continue;
                if(moving.Contains(i)) bottom=Mathf.Min(bottom,Vector3.Dot(rotation*f.VisualOffset,lift));
                else top=Mathf.Max(top,Vector3.Dot(f.VisualOffset,lift));
            }
            if(!float.IsInfinity(top) && !float.IsInfinity(bottom)) shift=Mathf.Max(0,top-bottom+spacing);
        }
        for(int i=0;i<pieces.Count;i++) if(moving.Contains(i))
        {
            var f=pieces[i].Rotate(origin,rotation);
            if(Mathf.Abs(Vector3.Dot(f.Normal,lift))>.9999f && Mathf.Abs(Vector3.Dot(f.Vertices[0].Position-origin,lift))<PaperModel.Epsilon)
                f=f.WithOffset(f.VisualOffset+lift*shift);
            pieces[i]=f;
        }
        var compact=new List<PaperModel.Face>();
        for(int i=0;i<model.Faces.Count;i++)
        {
            bool any=false;
            for(int j=ranges[i];j<ranges[i+1];j++) any |= moving.Contains(j);
            if(!any) compact.Add(model.Faces[i]);
            else if(tilted && ranges[i+1]-ranges[i]==2 &&
                moving.Contains(ranges[i])&&moving.Contains(ranges[i]+1)&&
                (pieces[ranges[i]].VisualOffset-pieces[ranges[i]+1].VisualOffset).sqrMagnitude<1e-12f)
                compact.Add(model.Faces[i].Rotate(origin,rotation).WithOffset(pieces[ranges[i]].VisualOffset));
            else for(int j=ranges[i];j<ranges[i+1];j++) compact.Add(pieces[j]);
        }
        var candidate=new PaperModel(compact, model.LayerSpacing);
        if (!SeamsIntact(candidate)) return false;
        if(Mathf.Abs(candidate.Area()-model.Area())>Mathf.Max(1e-5f,model.Area()*1e-4f)) return false;
        if(created!=null)
        {
            // Recover only the connected interfaces between the actual
            // moving and stationary partitions, including partial edges
            // and BOTH material layers of a fold through a stack.
            var topology=new PaperTopology(new PaperModel(pieces,model.LayerSpacing),null);
            foreach(var s in topology.Seams)
                if(moving.Contains(s.A)!=moving.Contains(s.B)&&s.OnAxis(origin,axis))
                    PaperCreases.Add(created,s.U,s.V);
        }
        result=candidate; return true;
    }
    // Compare both ends of every shared material interval in 3D.
    internal static bool SeamsIntact(PaperModel model)
    {
        const float eps = PaperModel.Epsilon;
        for (int i=0;i<model.Faces.Count;i++) for(int j=i+1;j<model.Faces.Count;j++)
        {
            var a=model.Faces[i]; var b=model.Faces[j];
            for(int k=0;k<a.Vertices.Count;k++) for(int l=0;l<b.Vertices.Count;l++)
            {
                var p=a.Vertices[k]; var q=a.Vertices[(k+1)%a.Vertices.Count];
                var r=b.Vertices[l]; var s=b.Vertices[(l+1)%b.Vertices.Count];
                Vector2 d=q.UV-p.UV, e=s.UV-r.UV;
                float len=d.magnitude; if(len<eps || e.sqrMagnitude<eps*eps) continue;
                d/=len;
                Vector2 u=r.UV-p.UV,v=s.UV-p.UV;
                if(Mathf.Abs(d.x*u.y-d.y*u.x)>eps || Mathf.Abs(d.x*v.y-d.y*v.x)>eps) continue;
                float lo=Mathf.Max(0,Mathf.Min(Vector2.Dot(u,d),Vector2.Dot(v,d)));
                float hi=Mathf.Min(len,Mathf.Max(Vector2.Dot(u,d),Vector2.Dot(v,d)));
                if(hi-lo<=eps) continue;
                for(int end=0;end<2;end++)
                {
                    float t=(end==0?lo:hi)/len;
                    Vector2 uv=Vector2.Lerp(p.UV,q.UV,t);
                    float w=Mathf.Clamp01(Vector2.Dot(uv-r.UV,e)/e.sqrMagnitude);
                    if((Vector3.Lerp(p.Position,q.Position,t)-Vector3.Lerp(r.Position,s.Position,w)).sqrMagnitude>0.0001f*0.0001f) return false;
                }
            }
        }
        return true;
    }
    // A flap cannot lift through a sheet resting on top of it. Carry only
    // overlapping material on the lifting side, never the opposite wing below it.
    private static bool CarriedLayer(PaperModel.Face a, PaperModel.Face b, Vector3 lift, float spacing)
    {
        if (Mathf.Abs(Vector3.Dot(a.Normal,lift)) < .9999f ||
            Mathf.Abs(Vector3.Dot(b.Normal,lift)) < .9999f) return false;
        if (Mathf.Abs(Vector3.Dot(b.Vertices[0].Position-a.Vertices[0].Position,lift)) > PaperModel.Epsilon) return false;
        if (Vector3.Dot(b.VisualOffset-a.VisualOffset,lift) <= Mathf.Max(PaperModel.Epsilon, spacing*.25f)) return false;
        return OverlapOnPlane(a,b,lift) && OverlapOnPlane(b,a,lift);
    }
    // Separating axis test for convex polygons. Touching edges alone do not
    // constitute contact over an area. Mathematical positions exclude offsets.
    internal static bool OverlapOnPlane(PaperModel.Face a, PaperModel.Face b, Vector3 normal)
    {
        for(int i=0;i<a.Vertices.Count;i++)
        {
            Vector3 edge=a.Vertices[(i+1)%a.Vertices.Count].Position-a.Vertices[i].Position;
            if(edge.sqrMagnitude < PaperModel.Epsilon*PaperModel.Epsilon) continue;
            Vector3 dir=Vector3.Cross(normal,edge).normalized;
            float amin=float.PositiveInfinity, amax=float.NegativeInfinity;
            float bmin=float.PositiveInfinity, bmax=float.NegativeInfinity;
            foreach(var v in a.Vertices){float d=Vector3.Dot(v.Position,dir);amin=Mathf.Min(amin,d);amax=Mathf.Max(amax,d);}
            foreach(var v in b.Vertices){float d=Vector3.Dot(v.Position,dir);bmin=Mathf.Min(bmin,d);bmax=Mathf.Max(bmax,d);}
            if(Mathf.Min(amax,bmax)-Mathf.Max(amin,bmin)<=PaperModel.Epsilon) return false;
        }
        return true;
    }
    private static bool OffAxisSeam(PaperModel.Face a, PaperModel.Face b, Vector3 origin, Vector3 axis)
    {
        const float eps=PaperModel.Epsilon;
        for(int i=0;i<a.Vertices.Count;i++) for(int j=0;j<b.Vertices.Count;j++)
        {
            var p=a.Vertices[i]; var q=a.Vertices[(i+1)%a.Vertices.Count];
            var r=b.Vertices[j]; var s=b.Vertices[(j+1)%b.Vertices.Count];
            Vector2 d=q.UV-p.UV; float len=d.magnitude; if(len<eps) continue; d/=len;
            Vector2 u=r.UV-p.UV,v=s.UV-p.UV;
            if(Mathf.Abs(d.x*u.y-d.y*u.x)>eps || Mathf.Abs(d.x*v.y-d.y*v.x)>eps) continue;
            float lo=Mathf.Max(0,Mathf.Min(Vector2.Dot(u,d),Vector2.Dot(v,d)));
            float hi=Mathf.Min(len,Mathf.Max(Vector2.Dot(u,d),Vector2.Dot(v,d)));
            if(hi-lo<=eps) continue;
            Vector3 x=Vector3.Lerp(p.Position,q.Position,lo/len), y=Vector3.Lerp(p.Position,q.Position,hi/len);
            if(Vector3.Cross(x-origin,axis).magnitude>eps || Vector3.Cross(y-origin,axis).magnitude>eps) return true;
        }
        return false;
    }
}