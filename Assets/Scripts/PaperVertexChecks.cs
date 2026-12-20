using System.Collections.Generic;
using UnityEngine;

// Optional regression component. No references and no changes to the scene.
public sealed class PaperVertexChecks : MonoBehaviour
{
    [ContextMenu("Run vertex opening checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        var paper=new PaperModel(2f,.00054f);
        var eye=new Vector3(0,5,-4);

        // A true multi-hinge open fan starting on a boundary corner.
        var pivot=new Vector3(-1,0,-1);
        var sectors=new List<PaperModel.Face>(paper.Faces);
        foreach(var direction in new[]{new Vector3(1,0,.5f),new Vector3(.5f,0,1)})
            sectors=SplitAll(sectors,pivot,Vector3.Cross(Vector3.up,direction).normalized);
        var fanModel=new PaperModel(sectors,paper.LayerSpacing);
        var fanMarks=new List<Vector4>{new Vector4(0,0,1,.5f),new Vector4(0,0,.5f,1)};
        int anchor=0;
        for(int i=1;i<sectors.Count;i++)
        {
            var a=PaperTopology.Center(sectors[i]);var b=PaperTopology.Center(sectors[anchor]);
            if(a.x-a.z>b.x-b.z)anchor=i;
        }
        var openFan=PaperCornerFan.Build(new PaperTopology(fanModel,fanMarks),
            new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=anchor,Point=pivot,UV=Vector2.zero},fanMarks,eye);
        Report("Open radial fan, two hinges move together",
            openFan!=null&&openFan.Joints.Count==2&&Moves(openFan,25,out _),ref ok,ref total);

        // Closed material loop at the intersection of two creases.
        var four=SplitAll(SplitAll(new List<PaperModel.Face>(paper.Faces),Vector3.zero,Vector3.right),
            Vector3.zero,Vector3.forward);
        var marks=new List<Vector4>{new Vector4(.5f,0,.5f,1),new Vector4(0,.5f,1,.5f)};
        var flat=new PaperModel(four,paper.LayerSpacing);
        var closed=At(flat,marks,Vector3.zero,0,eye);
        Report("Closed four-sector vertex on flat paper",
            closed!=null&&Moves(closed,40,out _),ref ok,ref total);

        // Rotate a whole half of the same creased sheet without changing UV.
        var partialFaces=new List<PaperModel.Face>();
        foreach(var f in four)
            partialFaces.Add(PaperTopology.Center(f).x>0?
                f.Rotate(Vector3.zero,Quaternion.AngleAxis(110,Vector3.forward)):f);
        var partial=new PaperModel(partialFaces,paper.LayerSpacing);
        var partialFan=At(partial,marks,Vector3.zero,0,eye);
        Report("Closed vertex opens from 110 degrees",
            partialFan!=null&&Moves(partialFan,-35,out _),ref ok,ref total);

        bool folded=FoldSolver.TryConnectedFoldMarked(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,180,true,out var first,out var firstMarks);
        PaperModel stack=paper;
        var secondMarks=new List<Vector4>();
        folded=folded&&FoldSolver.TryConnectedFoldMarked(first,0,Vector3.forward,Vector3.zero,
            Vector3.left,Vector3.forward,180,true,out stack,out secondMarks);
        if(folded)
        {
            marks=PaperCreases.Merge(firstMarks,secondMarks);
            int top=0;
            for(int i=1;i<stack.Faces.Count;i++)
                if(stack.Faces[i].VisualOffset.y>stack.Faces[top].VisualOffset.y)top=i;
            var packed=At(stack,marks,Vector3.zero,top,eye);
            bool opens=packed!=null&&Moves(packed,-60,out _);
            Report("Four-layer flat packet opens without swapping layers",opens,ref ok,ref total);
            // The outside vertex has two different material UV values but
            // both touch the same second-fold axis in 3D.
            var tip=new Vector3(-1,0,0);var topo=new PaperTopology(stack,marks);
            var uvs=new List<Vector2>();int tipFace=-1;
            foreach(var e in topo.Edges)
            {
                if((e.A-tip).sqrMagnitude<1e-8f)Add(e.U,e.Face);
                if((e.B-tip).sqrMagnitude<1e-8f)Add(e.V,e.Face);
            }
            void Add(Vector2 uv,int face)
            {
                if(tipFace<0||stack.Faces[face].VisualOffset.y>stack.Faces[tipFace].VisualOffset.y)tipFace=face;
                foreach(var u in uvs)if((uv-u).sqrMagnitude<1e-8f)return;
                uvs.Add(uv);
            }
            var tipFan=tipFace>=0?At(stack,marks,tip,tipFace,eye):null;
            Report("Coincident spatial tips with different UV coordinates select a linked hinge",
                uvs.Count>=2&&tipFan!=null&&Moves(tipFan,-30,out _),ref ok,ref total);
            if(opens)
            {
                bool reset=PaperCornerFan.TryFixed(packed,packed.Active,0,out var back,out float delta)
                    &&ReferenceEquals(back,stack)&&Mathf.Abs(delta)<.01f;
                Report("Last corner edit returns exactly to its source snapshot",reset,ref ok,ref total);
            }
        }
        else Report("Build two successive 180-degree folds",false,ref ok,ref total);
        Debug.Log($"Vertex opening checks: {ok}/{total} passed.");
    }
    static List<PaperModel.Face> SplitAll(List<PaperModel.Face> src,Vector3 p,Vector3 n)
    {
        var result=new List<PaperModel.Face>();
        foreach(var f in src)
        {
            FoldSolver.Split(f,p,n,out var a,out var b);
            if(a!=null)result.Add(a);if(b!=null)result.Add(b);
        }
        return result;
    }
    static PaperCornerFan.Fan At(PaperModel model,List<Vector4> marks,Vector3 point,int face,Vector3 eye)
    {
        var topo=new PaperTopology(model,marks);
        foreach(var edge in topo.Edges)
        {
            if(edge.Face!=face)continue;
            if((edge.A-point).sqrMagnitude<1e-8f)
                return PaperCornerFan.Build(topo,new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=face,Point=edge.A,UV=edge.U},marks,eye);
            if((edge.B-point).sqrMagnitude<1e-8f)
                return PaperCornerFan.Build(topo,new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=face,Point=edge.B,UV=edge.V},marks,eye);
        }
        return null;
    }
    static bool Moves(PaperCornerFan.Fan fan,float delta,out PaperModel result)
    {
        if(!PaperCornerFan.TryDelta(fan,delta,out result)||ReferenceEquals(result,fan.Source)||Mathf.Abs(fan.ActualDelta)<1)return false;
        if(!FoldSolver.SeamsIntact(result)||Mathf.Abs(result.Area()-fan.Source.Area())>.0004f||
            result.Faces.Count!=fan.Source.Faces.Count)return false;
        // Anchor must not move, sheet topology / material coordinates stay exact.
        for(int i=0;i<result.Faces.Count;i++)
        {
            var a=fan.Source.Faces[i];var b=result.Faces[i];
            if(a.Vertices.Count!=b.Vertices.Count)return false;
            for(int j=0;j<a.Vertices.Count;j++)
            {
                if((a.Vertices[j].UV-b.Vertices[j].UV).sqrMagnitude>1e-12f)return false;
                if((i==fan.Anchor||(a.Vertices[j].Position-fan.Pivot).sqrMagnitude<1e-8f)&&
                    (a.Vertices[j].Position-b.Vertices[j].Position).sqrMagnitude>1e-8f)return false;
            }
        }
        return true;
    }
    static void Report(string name,bool value,ref int ok,ref int total)
    {total++;if(value){ok++;Debug.Log(name+": OK");}else Debug.LogError(name+": FAILED");}
}
