using System.Collections.Generic;
using UnityEngine;

// Select a geometric crease or corner as well as an original paper edge.
// Pick by screen distance and depth. Vertices snap within a small radius.
internal static class PaperPicker
{
    internal enum Kind { None, Face, Edge, Corner }
    internal struct Hit
    {
        internal Kind Type;
        internal int Face;
        internal Vector3 Point,A,B;
        internal Vector2 UV;
        internal bool Crease;
        internal bool Valid=>Type!=Kind.None;
    }
    internal static bool Pick(PaperTopology topology, Transform paper, Camera cam,
        Vector2 cursor,float edgePixels,float cornerPixels,bool allowFace,out Hit hit)
        => Pick(topology,paper,cam,cursor,edgePixels,cornerPixels,allowFace,false,out hit);

    internal static bool Pick(PaperTopology topology, Transform paper, Camera cam,
        Vector2 cursor,float edgePixels,float cornerPixels,bool allowFace,bool preferFront,out Hit hit)
    {
        hit=default;
        var model=topology.Model;
        float vertexBest=cornerPixels*cornerPixels,edgeBest=edgePixels*edgePixels;
        float vertexDepth=float.PositiveInfinity,edgeDepth=float.PositiveInfinity;
        Hit vertex=default,edge=default;
        foreach(var e in topology.Edges)
        {
            var offset=model.Faces[e.Face].VisualOffset;
            var sa=cam.WorldToScreenPoint(paper.TransformPoint(e.A+offset));
            var sb=cam.WorldToScreenPoint(paper.TransformPoint(e.B+offset));
            if(sa.z<=cam.nearClipPlane||sb.z<=cam.nearClipPlane)continue;
            TestVertex(e.A,e.U,sa,e,model,paper,cam,cursor,ref vertex,ref vertexBest,ref vertexDepth,cornerPixels,preferFront);
            TestVertex(e.B,e.V,sb,e,model,paper,cam,cursor,ref vertex,ref vertexBest,ref vertexDepth,cornerPixels,preferFront);
            var d=(Vector2)(sb-sa);if(d.sqrMagnitude<.001f)continue;
            float t=Mathf.Clamp01(Vector2.Dot(cursor-(Vector2)sa,d)/d.sqrMagnitude);
            float distance=(cursor-((Vector2)sa+d*t)).sqrMagnitude;
            if(distance>edgePixels*edgePixels)continue;
            if(!preferFront&&distance>edgeBest+.25f)continue;
            // Interpolate depth correctly in perspective and orthographic cameras.
            float u=cam.orthographic?t:t*sa.z/((1-t)*sb.z+t*sa.z);
            var p=Vector3.Lerp(e.A,e.B,u);
            float z=cam.WorldToScreenPoint(paper.TransformPoint(p+offset)).z;
            if(!BetterLayer(distance,z,p,edgeBest,edgeDepth,edge,model,preferFront))continue;
            if(Occluded(model,paper,cam,p+offset,e.Face))continue;
            edgeBest=distance;edgeDepth=z;
            edge=new Hit{Type=Kind.Edge,Face=e.Face,Point=p,A=e.A,B=e.B,
                UV=Vector2.Lerp(e.U,e.V,u),Crease=e.Crease};
        }
        // A tight corner snap has priority over the adjacent edge.
        if(vertex.Valid){hit=vertex;return true;}
        if(edge.Valid){hit=edge;return true;}
        if(!allowFace)return false;
        var ray=cam.ScreenPointToRay(cursor);
        var origin=paper.InverseTransformPoint(ray.origin);
        var dir=paper.InverseTransformVector(ray.direction).normalized;
        float best=float.PositiveInfinity;
        for(int i=0;i<model.Faces.Count;i++)
        {
            var f=model.Faces[i];
            if(!RayHit(f,origin,dir,out float t,out var p)||t>=best)continue;
            best=t;hit=new Hit{Type=Kind.Face,Face=i,Point=p-f.VisualOffset};
        }
        return hit.Valid;
    }
    internal static List<Hit> NearbyCorners(PaperTopology topology,Transform paper,Camera cam,
        Vector2 cursor,float radius,Hit primary)
    {
        var ranked=new List<KeyValuePair<float,Hit>>();
        foreach(var e in topology.Edges)
        {
            AddCorner(e,e.A,e.U);AddCorner(e,e.B,e.V);
        }
        ranked.Sort((x,y)=>x.Key.CompareTo(y.Key));
        var result=new List<Hit>();
        if(primary.Type==Kind.Corner)result.Add(primary);
        foreach(var p in ranked)
        {
            bool exists=false;
            foreach(var h in result)
                if(h.Face==p.Value.Face&&(h.UV-p.Value.UV).sqrMagnitude<1e-10f){exists=true;break;}
            if(!exists)result.Add(p.Value);
            if(result.Count>=24)break;
        }
        return result;

        void AddCorner(PaperTopology.Edge e,Vector3 point,Vector2 uv)
        {
            var f=topology.Model.Faces[e.Face];
            var screen=cam.WorldToScreenPoint(paper.TransformPoint(point+f.VisualOffset));
            if(screen.z<=cam.nearClipPlane)return;
            float distance=(cursor-(Vector2)screen).sqrMagnitude;
            if(distance>radius*radius)return;
            // Accept visible corners or alternate layers at the same local
            // spatial point. Never tunnel to an unrelated hidden rear corner.
            if(Occluded(topology.Model,paper,cam,point+f.VisualOffset,e.Face)&&
                (!primary.Valid||(point-primary.Point).magnitude>Mathf.Max(.0003f,topology.Model.LayerSpacing*.5f)))return;
            ranked.Add(new KeyValuePair<float,Hit>(distance+screen.z*.001f,
                new Hit{Type=Kind.Corner,Face=e.Face,Point=point,A=e.A,B=e.B,UV=uv,Crease=e.Crease}));
        }
    }

    static bool Better(float distance,float depth,float best,float bestDepth,bool found)
        => !found || distance<best-.25f || (Mathf.Abs(distance-best)<=.25f&&depth<bestDepth);
    // Mathematical tips can coincide while their small visual layer offsets
    // shift them by a fraction of a pixel. Shift should pick the front skin,
    // not the hidden tip whose projection happens to be closer to the mouse.
    static bool BetterLayer(float distance,float depth,Vector3 point,float best,float bestDepth,
        Hit previous,PaperModel model,bool preferFront)
    {
        float samePoint=Mathf.Max(.0003f,model.LayerSpacing*2f);
        if(preferFront&&previous.Valid&&(point-previous.Point).sqrMagnitude<=samePoint*samePoint&&
            Mathf.Abs(Mathf.Sqrt(distance)-Mathf.Sqrt(best))<=3f&&Mathf.Abs(depth-bestDepth)>.000001f)
            return depth<bestDepth;
        return Better(distance,depth,best,bestDepth,previous.Valid);
    }
    static void TestVertex(Vector3 p,Vector2 uv,Vector3 screen,PaperTopology.Edge e,
        PaperModel model,Transform paper,Camera cam,Vector2 cursor,ref Hit best,ref float distanceBest,ref float depthBest,
        float radius,bool preferFront)
    {
        float d=(cursor-(Vector2)screen).sqrMagnitude;
        if(d>radius*radius||(!preferFront&&d>distanceBest+.25f)||
            !BetterLayer(d,screen.z,p,distanceBest,depthBest,best,model,preferFront))return;
        if(Occluded(model,paper,cam,p+model.Faces[e.Face].VisualOffset,e.Face))return;
        distanceBest=d;depthBest=screen.z;
        best=new Hit{Type=Kind.Corner,Face=e.Face,Point=p,A=e.A,B=e.B,UV=uv,Crease=e.Crease};
    }
    static bool RayHit(PaperModel.Face f,Vector3 origin,Vector3 dir,out float t,out Vector3 p)
    {
        t=0;p=default;var n=f.Normal;float den=Vector3.Dot(n,dir);
        if(Mathf.Abs(den)<1e-6f)return false;
        t=Vector3.Dot(n,f.Vertices[0].Position+f.VisualOffset-origin)/den;
        if(t<0)return false;p=origin+dir*t;
        for(int j=0;j<f.Vertices.Count;j++)
        {
            var a=f.Vertices[j].Position+f.VisualOffset;
            var b=f.Vertices[(j+1)%f.Vertices.Count].Position+f.VisualOffset;
            if(Vector3.Dot(Vector3.Cross((b-a).normalized,p-a),n)<-PaperModel.Epsilon*2)return false;
        }
        return true;
    }
    static bool Occluded(PaperModel model,Transform paper,Camera cam,Vector3 point,int own)
    {
        var world=paper.TransformPoint(point);
        var ray=cam.ScreenPointToRay(cam.WorldToScreenPoint(world));
        var origin=paper.InverseTransformPoint(ray.origin);
        var dir=paper.InverseTransformVector(ray.direction).normalized;
        float depth=Vector3.Dot(point-origin,dir);
        float tolerance=Mathf.Max(.00005f,model.LayerSpacing*.12f);
        for(int i=0;i<model.Faces.Count;i++)
        {
            if(i==own)continue;
            if(RayHit(model.Faces[i],origin,dir,out float t,out _)&&t<depth-tolerance)return true;
        }
        return false;
    }
}
