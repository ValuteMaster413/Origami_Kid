using System.Collections.Generic;
using UnityEngine;

// Optional regression checks: add to an empty GameObject and use the component
// context menu. No scene objects or rendered paper are modified.
public sealed class ReverseFoldChecks : MonoBehaviour
{
    [ContextMenu("Run reverse fold geometry checks")]
    public void RunChecks()
    {
        int passed=0,total=0;
        foreach(float angle in new[]{180f,175f,150f,90f,30f})
        foreach(int subdivisions in new[]{1,2,3})
        foreach(bool outside in new[]{false,true})
        {
            total++;
            if(Check(angle,subdivisions,outside))passed++;
        }
        foreach(bool outside in new[]{false,true})
        {
            total++;
            if(CheckFourLayers(outside))passed++;
        }
        Debug.Log($"Reverse fold checks: {passed}/{total} passed.");
    }

    // Two perpendicular 180 degree folds produce four stacked layers.
    private static bool CheckFourLayers(bool outside)
    {
        var paper=new PaperModel(2f,.00054f);
        if(!FoldSolver.TryConnectedFold(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,180f,true,out var first) ||
           !FoldSolver.TryConnectedFold(first,0,Vector3.forward,Vector3.zero,
            Vector3.left,Vector3.forward,180f,true,out var stack))
        {
            Debug.LogError("Four-layer test setup failed.");
            return false;
        }
        int seed=0;
        for(int i=1;i<stack.Faces.Count;i++)
            if(stack.Faces[i].VisualOffset.y>stack.Faces[seed].VisualOffset.y)seed=i;
        Vector3 radial=Vector3.left,spine=Vector3.back;
        float slope=outside?-.25f:.25f;
        Vector3 axis=(radial+slope*spine).normalized,side=(spine-slope*radial).normalized;
        bool ok=CompoundFoldSolver.TryReverse(stack,seed,new Vector3(0,0,-1),
            new Vector3(0,0,-.55f),axis,side,outside,
            out var result,out _,out _,out var reason);
        if(!ok||Mathf.Abs(result.Area()-paper.Area())>.0004f)
        {
            Debug.LogError($"Four-layer reverse test: outside={outside}: {reason}");
            return false;
        }
        Debug.Log($"Four-layer reverse test OK: outside={outside}, output={result.Faces.Count}.");
        return true;
    }

    private static bool Check(float fold,int subdivisions,bool outside)
    {
        var source=new PaperModel(2f,.00054f);
        // Flat base stays on x <= 0. Other half rotates around z.
        if(!FoldSolver.TryConnectedFold(source,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,fold,true,out var folded))
        {
            Debug.LogError($"Reverse test setup failed ({fold} degrees).");
            return false;
        }
        var pieces=new List<PaperModel.Face>(folded.Faces);
        // Artificial material subdivisions of both sides, across the old spine.
        // This exercises partial shared edges rather than coincident face counts.
        for(int k=1;k<subdivisions;k++)
        {
            float z=-1f+2f*k/subdivisions;
            var next=new List<PaperModel.Face>();
            foreach(var face in pieces)
            {
                FoldSolver.Split(face,new Vector3(0,0,z),Vector3.forward,out var pos,out var neg);
                if(pos!=null)next.Add(pos);
                if(neg!=null)next.Add(neg);
            }
            pieces=next;
        }
        var model=new PaperModel(pieces,folded.LayerSpacing);
        // Choose a point on the fixed half near the upper end of its spine.
        int seed=-1;
        for(int i=0;i<model.Faces.Count;i++)
        {
            var f=model.Faces[i];bool left=false,top=false;
            foreach(var v in f.Vertices){left|=v.Position.x<-.8f;top|=v.Position.z>.9f;}
            if(left&&top&&Vector3.Dot(f.Normal,Vector3.up)>.99f){seed=i;break;}
        }
        if(seed<0){Debug.LogError("Reverse test could not find the selected side.");return false;}
        Vector3 radial=Vector3.left, spine=Vector3.forward;
        float slope=outside?-.45f:.45f;
        Vector3 axis=(radial+slope*spine).normalized, side=(spine-slope*radial).normalized;
        Vector3 origin=new Vector3(0,0,.15f), grab=new Vector3(0,0,1f);
        bool ok=CompoundFoldSolver.TryReverse(model,seed,grab,origin,axis,side,
            outside,out var result,out _,out _,out var reason);
        if(!ok||Mathf.Abs(result.Area()-source.Area())>.0004f)
        {
            Debug.LogError($"Reverse test: angle={fold}, faces={model.Faces.Count}, outside={outside}: {reason}");
            return false;
        }
        Debug.Log($"Reverse test OK: angle={fold}, faces={model.Faces.Count}, outside={outside}, output={result.Faces.Count}.");
        return true;
    }
}
