using System.Collections.Generic;
using UnityEngine;

// Optional regression component. Context menu -> Run pocket checks.
// Exercises the actual solver and the input preparation geometry.
public sealed class PaperPocketChecks : MonoBehaviour
{
    [ContextMenu("Run pocket checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        foreach(float mirror in new[]{1f,-1f})
        {
            var paper=new PaperModel(2f,.00054f);
            var side=(Vector3.right-Vector3.forward).normalized*mirror;
            var axis=Vector3.Cross(side,Vector3.up);
            var side2=(Vector3.right+Vector3.forward).normalized;
            var axis2=Vector3.Cross(side2,Vector3.up);
            bool prepared=FoldSolver.TryConnectedFoldMarked(paper,0,side,Vector3.zero,
                axis,side,180,true,out var triangle,out var m1);
            PaperModel packet=paper;var m2=new List<Vector4>();
            prepared=prepared&&FoldSolver.TryConnectedFoldMarked(triangle,Top(triangle,Vector3.up,0),
                side2,Vector3.zero,axis2,side2,180,true,out packet,out m2);
            Report($"Double triangle setup (mirror {mirror})",prepared,ref ok,ref total);
            if(!prepared)continue;
            var marks=PaperCreases.Merge(m1,m2);
            int top=Top(packet,Vector3.up,0);
            var fan=AtCenter(packet,marks,top);
            bool explicitMotion=false;
            if(fan!=null&&PaperCornerFan.PrepareOptions(fan))
            {
                int selected=fan.Active;
                PaperCornerFan.TryDelta(fan,-5,out _);
                PaperCornerFan.TryDelta(fan,35,out _);
                PaperCornerFan.TryDelta(fan,-18,out _);
                explicitMotion=fan.Active==selected;
            }
            Report($"Corner mechanism never changes across drag directions ({mirror})",explicitMotion,ref ok,ref total);
            var plans=PaperPocketSolver.Candidates(new PaperTopology(packet,marks),
                FaceHit(packet,top),new Vector3(0,5,0));
            bool first=plans.Count>0;
            PaperModel firstPose=packet;
            if(first)
            {
                var p=plans[0];
                first=PaperPocketSolver.TryAngle(p,70,out var mid)&&Valid(paper,mid)&&
                    PaperPocketSolver.TryAngle(p,180,out firstPose)&&Valid(paper,firstPose);
                marks=PaperCreases.Merge(marks,p.Marks);
            }
            Report($"First continuous squash ({mirror})",first,ref ok,ref total);
            if(!first)continue;
            // Original two unsquashed triangular walls have full sector area.
            int back=Top(firstPose,Vector3.down,paper.Area()*.20f);
            var second=back>=0?PaperPocketSolver.Candidates(new PaperTopology(firstPose,marks),
                FaceHit(firstPose,back),new Vector3(0,-5,0)):new List<PaperPocketSolver.Plan>();
            bool final=second.Count>0&&PaperPocketSolver.TryAngle(second[0],180,out var square)&&
                Valid(paper,square)&&IsSquareBase(square);
            Report($"Second squash creates square base with aligned four tips ({mirror})",final,ref ok,ref total);
        }
        Debug.Log($"Pocket checks: {ok}/{total} passed.");
    }
    static int Top(PaperModel model,Vector3 side,float minArea)
    {
        int best=-1;float h=float.NegativeInfinity;
        for(int i=0;i<model.Faces.Count;i++)
        {
            var f=model.Faces[i];if(f.Area()<minArea)continue;
            float x=Vector3.Dot(f.VisualOffset,side);
            if(x>h){h=x;best=i;}
        }
        return best;
    }
    static PaperPicker.Hit FaceHit(PaperModel model,int i)
        =>new PaperPicker.Hit{Type=PaperPicker.Kind.Face,Face=i,Point=PaperTopology.Center(model.Faces[i])};
    static PaperCornerFan.Fan AtCenter(PaperModel model,List<Vector4> marks,int face)
    {
        var t=new PaperTopology(model,marks);
        foreach(var e in t.Edges)
        {
            if(e.Face!=face)continue;
            if(e.A.sqrMagnitude<1e-8f)return PaperCornerFan.Build(t,new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=face,Point=e.A,UV=e.U},marks,new Vector3(0,5,0));
            if(e.B.sqrMagnitude<1e-8f)return PaperCornerFan.Build(t,new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=face,Point=e.B,UV=e.V},marks,new Vector3(0,5,0));
        }
        return null;
    }
    static bool Valid(PaperModel paper,PaperModel after)
        =>FoldSolver.SeamsIntact(after)&&Mathf.Abs(paper.Area()-after.Area())<.0004f;
    static bool IsSquareBase(PaperModel paper)
    {
        var points=new List<Vector3>();var corners=new HashSet<Vector2>();Vector3 tip=default;bool got=false;
        foreach(var f in paper.Faces)foreach(var v in f.Vertices)
        {
            bool exists=false;foreach(var p in points)if((p-v.Position).sqrMagnitude<1e-8f){exists=true;break;}
            if(!exists)points.Add(v.Position);
            if((v.UV.x<1e-5f||v.UV.x>1-1e-5f)&&(v.UV.y<1e-5f||v.UV.y>1-1e-5f))
            {
                if(got&&(v.Position-tip).sqrMagnitude>1e-8f)return false;
                tip=v.Position;got=true;corners.Add(new Vector2(Mathf.Round(v.UV.x),Mathf.Round(v.UV.y)));
            }
        }
        if(points.Count!=4||corners.Count!=4||paper.Faces.Count!=8)return false;
        foreach(var p in points)
        {
            // With a size-2 source, the square base has side length 1.
            int edges=0;foreach(var q in points)if(Mathf.Abs((p-q).magnitude-1)<.0002f)edges++;
            if(edges!=2)return false;
        }
        return true;
    }
    static void Report(string name,bool value,ref int ok,ref int total)
    {total++;if(value){ok++;Debug.Log(name+": OK");}else Debug.LogError(name+": FAILED");}
}
