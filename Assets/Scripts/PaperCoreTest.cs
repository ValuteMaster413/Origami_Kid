using UnityEngine;
public sealed class PaperCoreTest : MonoBehaviour
{
    [ContextMenu("Run geometry checks")]
    public void RunChecks()
    {
        var model=new PaperModel(2f);
        Check(model,Vector3.zero,Vector3.forward,Vector3.right,90);
        Check(model,Vector3.zero,new Vector3(1,0,1),Vector3.right,45);
        Check(model,new Vector3(.4f,0,0),Vector3.forward,Vector3.right,120);
        Debug.Assert(!FoldSolver.TryPlanarFold(model,new Vector3(3,0,0),Vector3.forward,Vector3.right,90,out _),"Outside fold must fail");
        Debug.Log("Geometry checks finished; inspect Console for assertions.");
    }
    private static void Check(PaperModel model,Vector3 origin,Vector3 axis,Vector3 side,float angle)
    {
        bool ok=FoldSolver.TryPlanarFold(model,origin,axis,side,angle,out var folded);
        Debug.Assert(ok,"Fold failed"); if(!ok)return;
        Debug.Assert(folded.Faces.Count==2,"Expected two faces");
        Debug.Assert(Mathf.Abs(folded.Area()-4)<.0001f,"Area changed");
        Debug.Assert(PaperModel.Adjacent(folded.Faces[0],folded.Faces[1]),"Lost material adjacency");
        Debug.Assert(model.Faces.Count==1,"Original state mutated");
    }
}
