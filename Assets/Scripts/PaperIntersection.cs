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
