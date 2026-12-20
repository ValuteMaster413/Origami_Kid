using System.Collections.Generic;
using UnityEngine;

// Optional regression checks: add on an empty object, context menu -> Run.
public sealed class PaperSnapChecks : MonoBehaviour
{
    [ContextMenu("Run snapping and crease checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        var paper=new PaperModel(2f,.00054f);
        var marks=new List<Vector4>();
        PaperCreases.Add(marks,new Vector2(0,.5f),new Vector2(.5f,.5f));
        PaperCreases.Add(marks,new Vector2(1,.5f),new Vector2(.5f,.5f));
        Report("Two split crease intervals merge to a whole crease",
            marks.Count==1&&Length(marks[0])>.9999f,ref ok,ref total);
        PaperCreases.Add(marks,new Vector2(0,.501f),new Vector2(1,.501f));
        Report("Distinct material lines are not welded after creation",marks.Count==2,ref ok,ref total);
        bool firstOk=FoldSolver.TryConnectedFoldMarked(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,180,true,out var first,out var firstMarks);
        PaperModel opened=paper;var secondMarks=new List<Vector4>();
        bool secondOk=firstOk&&FoldSolver.TryConnectedFoldMarked(first,0,Vector3.forward,Vector3.zero,
            Vector3.left,Vector3.forward,180,true,out _,out secondMarks);
        Report("Second fold through both layers records both material halves",
            secondOk&&FullHorizontal(secondMarks),ref ok,ref total);
        bool openOk=firstOk&&FoldSolver.TryConnectedFoldMarked(first,0,Vector3.forward,Vector3.zero,
            Vector3.left,Vector3.forward,0,true,out opened,out var openedMarks);
        Report("Zero-degree re-edit preserves split topology",
            openOk&&opened.Faces.Count>=4&&FoldSolver.SeamsIntact(opened)&&
            Mathf.Abs(opened.Area()-paper.Area())<.0004f,ref ok,ref total);

        // Render regression: a crease lying exactly on two adjacent convex
        // polygons must draw two complementary half-ribbons.
        FoldSolver.Split(paper.Faces[0],Vector3.zero,Vector3.right,out var pos,out var neg);
        float width=.001f;
        var a=PaperCreases.ClipStrip(pos,new Vector2(.5f,0),new Vector2(.5f,1),width);
        var b=PaperCreases.ClipStrip(neg,new Vector2(.5f,0),new Vector2(.5f,1),width);
        Report("Strip clips onto both neighbours without missing half",
            a!=null&&b!=null&&Mathf.Abs(Area(a)+Area(b)-width)<.00001f,ref ok,ref total);
        // Keep the freshly opened fold recorded. Its topology must still
        // offer that hinge even if all normals are now identical.
        bool flatOk=FoldSolver.TryConnectedFoldMarked(paper,0,Vector3.right,Vector3.zero,
            Vector3.forward,Vector3.right,0,true,out var flat,out var flatMarks);
        Report("Flat crease remains selectable",
            flatOk&&new PaperTopology(flat,flatMarks).Seams.Exists(s=>s.Crease),ref ok,ref total);

        var go=new GameObject("Temporary snapping test camera"){hideFlags=HideFlags.HideAndDontSave};
        var paperGo=new GameObject("Temporary coordinate frame"){hideFlags=HideFlags.HideAndDontSave};
        try
        {
            var camera=go.AddComponent<Camera>();camera.enabled=false;camera.orthographic=true;camera.orthographicSize=2;
            go.transform.position=new Vector3(0,5,0);go.transform.rotation=Quaternion.LookRotation(Vector3.down,Vector3.forward);
            var grab=new Vector3(-1,0,-1);var target=new Vector3(1,0,1);
            var snapper=new PaperSnapSolver(new PaperTopology(paper,null),0,paperGo.transform,camera,2,20,grab);
            var snap=snapper.Solve(grab,target+new Vector3(-.002f,0,.002f),Vector3.up,true);
            var reflected=snap.Origin+Quaternion.AngleAxis(180,snap.Axis)*(grab-snap.Origin);
            Report("Near corner target becomes an exact corner alignment",
                snap.Snapped&&(reflected-target).sqrMagnitude<1e-8f,ref ok,ref total);
            if(flatOk)
            {
                grab=Vector3.left;target=Vector3.right;
                var topology=new PaperTopology(flat,flatMarks);
                var s=new PaperSnapSolver(topology,0,paperGo.transform,camera,2,20,grab);
                var existing=s.Solve(grab,target+new Vector3(-.002f,0,.001f),Vector3.up,true);
                Report("Almost parallel duplicate cut reuses the recorded line",
                    existing.Snapped&&existing.Label=="Existing crease"&&
                    Mathf.Abs(existing.Origin.x)<1e-5f&&Mathf.Abs(Vector3.Dot(existing.Axis,Vector3.forward))>.99999f,
                    ref ok,ref total);
            }
            else Report("Existing crease setup",false,ref ok,ref total);
        }
        finally
        {
            if(Application.isPlaying){Destroy(go);Destroy(paperGo);}
            else{DestroyImmediate(go);DestroyImmediate(paperGo);}
        }
        Debug.Log($"Snapping and crease checks: {ok}/{total} passed.");
    }
    static bool FullHorizontal(List<Vector4> marks)
    {
        float total=0;foreach(var m in marks)
            if(Mathf.Abs(m.y-.5f)<.0001f&&Mathf.Abs(m.w-.5f)<.0001f)total+=Length(m);
        return Mathf.Abs(total-1)<.0001f;
    }
    static float Length(Vector4 m)=>Vector2.Distance(new Vector2(m.x,m.y),new Vector2(m.z,m.w));
    static float Area(List<Vector2> p)
    {
        float a=0;for(int i=0;i<p.Count;i++){var x=p[i];var y=p[(i+1)%p.Count];a+=x.x*y.y-x.y*y.x;}
        return Mathf.Abs(a)*.5f;
    }
    static void Report(string name,bool value,ref int ok,ref int total)
    {total++;if(value){ok++;Debug.Log(name+": OK");}else Debug.LogError(name+": FAILED");}
}
