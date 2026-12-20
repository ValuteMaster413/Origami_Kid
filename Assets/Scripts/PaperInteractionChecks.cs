using System.Collections.Generic;
using UnityEngine;

// Optional, no scene or controller data modified. Run the context menu
// command on an empty GameObject in Unity.
public sealed class PaperInteractionChecks : MonoBehaviour
{
    [ContextMenu("Run paper interaction checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        var paper=new PaperModel(2f,.00054f);
        var marks=new List<Vector4>{new Vector4(.5f,0,.5f,1)};
        if(FoldSolver.TryConnectedFold(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,110,true,out var folded))
        {
            int seed=0;for(int i=1;i<folded.Faces.Count;i++)
                if(Vector3.Dot(folded.Faces[i].Normal,Vector3.up)<Vector3.Dot(folded.Faces[seed].Normal,Vector3.up))seed=i;
            var hit=new PaperPicker.Hit{Type=PaperPicker.Kind.Face,Face=seed,
                Point=PaperTopology.Center(folded.Faces[seed])};
            var plans=PaperHingeSolver.Candidates(new PaperTopology(folded,marks),hit,new Vector3(0,5,-4));
            var unfolded=folded;
            bool opened=plans.Count>0&&PaperHingeSolver.TryAngle(plans[0],0,out unfolded)&&Valid(paper,unfolded)&&
                Vector3.Angle(unfolded.Faces[0].Normal,unfolded.Faces[1].Normal)<.1f;
            Report("Select and open a previously created 110-degree crease",opened,ref ok,ref total);
            bool rec=opened&&PaperHingeSolver.Candidates(new PaperTopology(unfolded,marks),hit,new Vector3(0,5,-4)).Count>0;
            Report("A fully opened marked crease is still selectable",rec,ref ok,ref total);
        }
        else {Report("Partial fold setup",false,ref ok,ref total);total++;}
        if(FoldSolver.TryConnectedFold(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,180,true,out var first)&&
            FoldSolver.TryConnectedFold(first,0,Vector3.forward,Vector3.zero,
                Vector3.left,Vector3.forward,180,true,out var stack))
        {
            bool internalCorner=false;
            var topology=new PaperTopology(stack,new List<Vector4>());
            foreach(var e in topology.Edges)
                if(e.Crease&&((e.U-new Vector2(.5f,.5f)).sqrMagnitude<1e-8f||
                              (e.V-new Vector2(.5f,.5f)).sqrMagnitude<1e-8f))internalCorner=true;
            Report("Interior material corner exists in the selectable feature set",internalCorner,ref ok,ref total);
        }
        else Report("Four-layer setup",false,ref ok,ref total);
        var origin=new Vector3(-1,0,-1);
        var sectors=new List<PaperModel.Face>(paper.Faces);
        foreach(var direction in new[]{new Vector3(1,0,.5f),new Vector3(.5f,0,1)})
        {
            var next=new List<PaperModel.Face>();
            foreach(var f in sectors)
            {
                FoldSolver.Split(f,origin,Vector3.Cross(Vector3.up,direction).normalized,out var a,out var b);
                if(a!=null)next.Add(a);if(b!=null)next.Add(b);
            }
            sectors=next;
        }
        var packet=new PaperModel(sectors,paper.LayerSpacing);
        var fanMarks=new List<Vector4>{new Vector4(0,0,1,.5f),new Vector4(0,0,.5f,1)};
        int anchor=0;
        for(int i=1;i<sectors.Count;i++)
        {
            var a=PaperTopology.Center(sectors[i]);var b=PaperTopology.Center(sectors[anchor]);
            if(a.x-a.z>b.x-b.z)anchor=i;
        }
        var corner=new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=anchor,Point=origin,UV=Vector2.zero};
        var fan=PaperCornerFan.Build(new PaperTopology(packet,fanMarks),corner,fanMarks,new Vector3(0,5,-4));
        var closed=packet;
        bool fanOk=fan!=null&&fan.Joints.Count==2&&PaperCornerFan.TryDelta(fan,25,out closed)&&
            !ReferenceEquals(closed,packet)&&Valid(packet,closed);
        if(fanOk)
        {
            foreach(var f in closed.Faces)foreach(var v in f.Vertices)
                if(v.UV.sqrMagnitude<1e-8f&&(v.Position-origin).sqrMagnitude>1e-8f)fanOk=false;
        }
        Report("Two independently hinged radial panels, common corner unchanged",fanOk,ref ok,ref total);
        Debug.Log($"Paper interaction checks: {ok}/{total} passed.");
    }
    static bool Valid(PaperModel before,PaperModel after)
        => Mathf.Abs(before.Area()-after.Area())<.0004f&&FoldSolver.SeamsIntact(after);
    static void Report(string name,bool ok,ref int count,ref int total)
    {
        total++;if(ok){count++;Debug.Log(name+": OK");}else Debug.LogError(name+": FAILED");
    }
}
