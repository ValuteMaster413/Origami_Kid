using System.Collections.Generic;
using UnityEngine;

// Replaces the optional Stage 16 check so there are no references to the
// reverted PickExpanded/Symmetric API. Add to an empty object, then use
// "Run local pocket checks" in the component context menu.
public sealed class PaperLocalChecks : MonoBehaviour
{
    const float Spacing=.00054f;
    [ContextMenu("Run local pocket checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        foreach(float mirror in new[]{1f,-1f})
        foreach(float start in new[]{0f,30f,90f})
        {
            total++;
            if(Check(mirror,start,out string error)){ok++;Debug.Log($"Middle flap {mirror}, {start}: OK");}
            else Debug.LogError($"Middle flap {mirror}, {start}: {error}");
        }
        Debug.Log($"Middle flap tests: {ok}/{total}");
    }
    static PaperModel.Face Tri(Vector2 a,Vector2 b,Vector2 c,Vector3 p,Vector3 q,Vector3 r,Vector3 offset)
        =>new PaperModel.Face(new[]{new PaperModel.Vertex(a,p),new PaperModel.Vertex(b,q),new PaperModel.Vertex(c,r)},offset);
    static void AddEar(List<PaperModel.Face> faces,List<Vector4> marks,float u,Vector3 e,Vector3 offset)
    {
        Vector2 a=new Vector2(u,.08f),b=new Vector2(u+.12f,.08f),c=new Vector2(u,.20f),d=new Vector2(u,.02f);
        faces.Add(Tri(a,b,c,Vector3.zero,Vector3.right,e,offset));
        // Each ear is a separate base-hinged local material patch.
        faces.Add(Tri(a,d,b,Vector3.zero,-Vector3.forward*.18f,Vector3.right,offset));
        PaperCreases.Add(marks,a,b);
    }
    static bool Check(float mirror,float start,out string error)
    {
        Vector3 o=Vector3.zero,x=Vector3.right,front=Vector3.forward;
        Vector3 e=Quaternion.AngleAxis(mirror*start,x)*front;
        Vector3 n=Vector3.Cross(x,e).normalized;
        // The middle double flap has its own two material wall bases.
        // Ear patches are disjoint local samples, not a full square fold recipe.
        Vector2 uv=new Vector2(.45f,.40f),tip=new Vector2(.45f,.65f),
            l=new Vector2(.25f,.40f),r=new Vector2(.65f,.40f),d=new Vector2(.45f,.15f);
        var faces=new List<PaperModel.Face>{
            Tri(uv,d,l,o,-front,x,-n*Spacing),
            Tri(uv,r,d,o,x,-front,n*Spacing),
            Tri(uv,l,tip,o,x,e,-mirror*n*Spacing),
            Tri(uv,tip,r,o,e,x,mirror*n*Spacing)
        };
        var marks=new List<Vector4>();PaperCreases.Add(marks,uv,l);PaperCreases.Add(marks,uv,r);
        PaperCreases.Add(marks,uv,tip);
        AddEar(faces,marks,.02f,front,-mirror*Vector3.Cross(x,front)*Spacing*2);
        AddEar(faces,marks,.80f,-front,Vector3.up*Spacing*3);
        var model=new PaperModel(faces,Spacing);
        var hit=new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=3,Point=e,UV=tip};
        error="Could not recognise the central doubled flap.";
        var plan=PaperMuzzleSolver.Build(new PaperTopology(model,marks),hit,Vector3.up*3,2f);
        if(plan==null)return false;
        error="Did not reach a 150-degree progress pose.";
        if(!PaperMuzzleSolver.TryAngle(plan,150,out var folded,out float actual)||actual<149.9f)return false;
        error="Material seams or area changed.";
        if(!FoldSolver.SeamsIntact(folded)||Mathf.Abs(folded.Area()-model.Area())>.0002f)return false;
        error="A stationary ear or body polygon moved.";
        for(int i=0;i<folded.Faces.Count;i++)
        {
            if(plan.IsMoving(i))continue;
            var a=plan.Split.Faces[i];var b=folded.Faces[i];
            if(a.Vertices.Count!=b.Vertices.Count)return false;
            for(int j=0;j<a.Vertices.Count;j++)
                if((a.Vertices[j].Position-b.Vertices[j].Position).sqrMagnitude>1e-10f)return false;
        }
        error="Return motion failed.";
        return PaperMuzzleSolver.TryAngle(plan,0,out var closed,out float zero)&&zero<.001f&&
            FoldSolver.SeamsIntact(closed)&&Mathf.Abs(closed.Area()-model.Area())<.0002f;
    }
}
