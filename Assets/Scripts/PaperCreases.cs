using System.Collections.Generic;
using UnityEngine;

// A crease is a material-space interval. Never use a rendered edge or
// screen position as its identity. Only numerical overlap is merged here;
// deliberate assist/snapping happens BEFORE the geometry is cut.
internal static class PaperCreases
{
    const float E=PaperModel.Epsilon*2f;
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;

    internal static void Add(List<Vector4> marks,Vector2 a,Vector2 b)
    {
        if((b-a).sqrMagnitude<=E*E||PaperTopology.Boundary(a,b))return;
        Vector2 axis=(b-a).normalized;
        float lo=0,hi=(b-a).magnitude;
        // Repeat because a newly extended interval can touch an earlier one.
        bool changed;
        do
        {
            changed=false;
            for(int i=marks.Count-1;i>=0;i--)
            {
                var m=marks[i];var p=new Vector2(m.x,m.y);var q=new Vector2(m.z,m.w);
                if(Mathf.Abs(Cross(axis,p-a))>E||Mathf.Abs(Cross(axis,q-a))>E)continue;
                float x=Vector2.Dot(p-a,axis),y=Vector2.Dot(q-a,axis);
                float left=Mathf.Min(x,y),right=Mathf.Max(x,y);
                if(right<lo-E||left>hi+E)continue;
                lo=Mathf.Min(lo,left);hi=Mathf.Max(hi,right);
                marks.RemoveAt(i);changed=true;
            }
        }while(changed);
        var u=a+axis*lo;var v=a+axis*hi;
        marks.Add(new Vector4(u.x,u.y,v.x,v.y));
    }
    internal static List<Vector4> Merge(IReadOnlyList<Vector4> old,IReadOnlyList<Vector4> extra)
    {
        var result=new List<Vector4>();
        if(old!=null)foreach(var m in old)Add(result,new Vector2(m.x,m.y),new Vector2(m.z,m.w));
        if(extra!=null)foreach(var m in extra)Add(result,new Vector2(m.x,m.y),new Vector2(m.z,m.w));
        return result;
    }
    internal static List<Vector4> OnAxis(PaperModel model,Vector3 origin,Vector3 axis)
    {
        var marks=new List<Vector4>();
        var topology=new PaperTopology(model,null);
        foreach(var s in topology.Seams)
            if(s.OnAxis(origin,axis))Add(marks,s.U,s.V);
        return marks;
    }
    // Clip the whole narrow ribbon, not just its centre line. A crease on a
    // polygon boundary then contributes its half on each neighbour. There is
    // no strict floating-point rejection of a line lying on the boundary.
    internal static List<Vector2> ClipStrip(PaperModel.Face face,Vector2 a,Vector2 b,float width)
    {
        var d=b-a;if(d.sqrMagnitude<=1e-12f||width<=0)return null;
        var half=new Vector2(-d.y,d.x).normalized*width*.5f;
        var v=face.Vertices;float winding=0;
        Vector2 min=v[0].UV,max=v[0].UV;
        for(int i=0;i<v.Count;i++)
        {
            winding+=Cross(v[i].UV,v[(i+1)%v.Count].UV);
            min=Vector2.Min(min,v[i].UV);max=Vector2.Max(max,v[i].UV);
        }
        if(Mathf.Abs(winding)<1e-12f)return null;
        var sm=Vector2.Min(a,b)-Vector2.one*width;var sx=Vector2.Max(a,b)+Vector2.one*width;
        if(sx.x<min.x||sm.x>max.x||sx.y<min.y||sm.y>max.y)return null;
        var polygon=new List<Vector2>{a-half,b-half,b+half,a+half};
        float sign=Mathf.Sign(winding);
        const float clipE=1e-7f;
        for(int i=0;i<v.Count;i++)
        {
            var p=v[i].UV;var edge=v[(i+1)%v.Count].UV-p;
            if(edge.sqrMagnitude<1e-14f)continue;
            edge.Normalize();
            var next=new List<Vector2>();
            for(int j=0;j<polygon.Count;j++)
            {
                var x=polygon[j];var y=polygon[(j+1)%polygon.Count];
                float s=sign*Cross(edge,x-p),t=sign*Cross(edge,y-p);
                if(Mathf.Abs(s)<clipE)s=0;if(Mathf.Abs(t)<clipE)t=0;
                bool inside=s>=0,other=t>=0;
                if(inside)next.Add(x);
                if(inside!=other)next.Add(Vector2.Lerp(x,y,s/(s-t)));
            }
            if(next.Count<3)return null;
            polygon=next;
        }
        float area=0;for(int i=0;i<polygon.Count;i++)area+=Cross(polygon[i],polygon[(i+1)%polygon.Count]);
        return Mathf.Abs(area)>1e-12f?polygon:null;
    }

    internal struct SurfaceMap
    {
        internal Vector2 UV;
        internal Vector3 P,U,V;
        internal Vector3 Map(Vector2 uv){var d=uv-UV;return P+U*d.x+V*d.y;}
    }
    internal static bool TryMap(PaperModel.Face f,out SurfaceMap map)
    {
        map=default;var v=f.Vertices;var o=v[0];float best=0;
        for(int i=1;i<v.Count-1;i++)
        {
            var u=v[i].UV-o.UV;var w=v[i+1].UV-o.UV;float det=Cross(u,w);
            if(Mathf.Abs(det)<=best+1e-12f)continue;
            var a=v[i].Position-o.Position;var b=v[i+1].Position-o.Position;
            map=new SurfaceMap{UV=o.UV,P=o.Position,U=(a*w.y-b*u.y)/det,V=(b*u.x-a*w.x)/det};
            best=Mathf.Abs(det);
        }
        return best>1e-12f;
    }
    internal static bool Inside(PaperModel.Face f,Vector2 uv)
    {
        var v=f.Vertices;float winding=0;
        for(int i=0;i<v.Count;i++)winding+=Cross(v[i].UV,v[(i+1)%v.Count].UV);
        float sign=Mathf.Sign(winding);
        for(int i=0;i<v.Count;i++)
        {
            var a=v[i].UV;var d=v[(i+1)%v.Count].UV-a;
            if(sign*Cross(d.normalized,uv-a)<-E)return false;
        }
        return true;
    }
}
