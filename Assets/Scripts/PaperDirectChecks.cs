using System.Collections.Generic;
using UnityEngine;

// Optional regression component. Context menu -> Run direct folding checks.
public sealed class PaperDirectChecks : MonoBehaviour
{
    [ContextMenu("Run direct folding checks")]
    public void RunChecks()
    {
        int ok=0,total=0;
        var paper=new PaperModel(2f,.00054f);
        var eye=new Vector3(0,5,-4);
        var flatFaces=new List<PaperModel.Face>(paper.Faces);
        foreach(var n in new[]{(Vector3.right-Vector3.forward).normalized,(Vector3.right+Vector3.forward).normalized})
        {
            var next=new List<PaperModel.Face>();
            foreach(var f in flatFaces)
            {
                FoldSolver.Split(f,Vector3.zero,n,out var a,out var b);
                if(a!=null)next.Add(a);if(b!=null)next.Add(b);
            }
            flatFaces=next;
        }
        var flat=new PaperModel(flatFaces,paper.LayerSpacing);
        var marks=new List<Vector4>{new Vector4(0,0,1,1),new Vector4(0,1,1,0)};
        var p=PaperBaseSolver.Build(new PaperTopology(flat,marks),CenterHit(flat),eye);
        bool works=p!=null;
        PaperModel mid=flat;
        if(works)works=PaperBaseSolver.TryAngle(p,75,out mid,out float actual)&&Mathf.Abs(actual-75)<.1f&&Valid(paper,mid);
        Report("One drag from crossed creases opens the eight-sector mechanism",works,ref ok,ref total);
        if(works)
        {
            marks=PaperCreases.Merge(marks,p.Marks);
            var resumed=PaperBaseSolver.Build(new PaperTopology(mid,marks),CenterHit(mid),eye);
            PaperModel collapsed=mid;
            bool both=resumed!=null&&
                PaperBaseSolver.TryAngle(resumed,0,out var open,out float a)&&a<.1f&&Valid(paper,open)&&
                PaperBaseSolver.TryAngle(resumed,180,out collapsed,out float b)&&b>179.9f&&Valid(paper,collapsed);
            Report("Release and grab again, both directions reach exact endpoints",both,ref ok,ref total);
            if(both)
            {
                var again=PaperBaseSolver.Build(new PaperTopology(collapsed,marks),CenterHit(collapsed),eye);
                bool reopen=again!=null&&PaperBaseSolver.TryAngle(again,0,out var opened,out float angle)&&
                    angle<.1f&&Valid(paper,opened)&&Flat(opened);
                Report("Completely closed square base can be grabbed and opened again",reopen,ref ok,ref total);
            }
        }
        foreach(float mirror in new[]{1f,-1f})
        {
            var side=(Vector3.right-Vector3.forward).normalized*mirror;
            var side2=(Vector3.right+Vector3.forward).normalized;
            bool setup=FoldSolver.TryConnectedFoldMarked(paper,0,side,Vector3.zero,
                Vector3.Cross(side,Vector3.up),side,180,true,out var first,out var m1);
            PaperModel packet=paper;var m2=new List<Vector4>();
            setup=setup&&FoldSolver.TryConnectedFoldMarked(first,Top(first),side2,Vector3.zero,
                Vector3.Cross(side2,Vector3.up),side2,180,true,out packet,out m2);
            if(!setup){Report("Double triangle setup",false,ref ok,ref total);continue;}
            var creases=PaperCreases.Merge(m1,m2);int face=Top(packet);
            var hit=Corner(packet,face);
            var pocket=PaperPocketSolver.Pick(new PaperTopology(packet,creases),hit,eye);
            PaperModel part=packet;
            bool can=pocket!=null&&PaperPocketSolver.TryAngle(pocket,70,out part,out float angle)&&
                Mathf.Abs(angle-70)<.1f&&Valid(paper,part);
            Report($"Direct pocket drag from a corner, mirror {mirror}",can,ref ok,ref total);
            if(!can)continue;
            creases=PaperCreases.Merge(creases,pocket.Marks);
            int moving=-1;
            for(int i=0;i<part.Faces.Count;i++)if(pocket.Groups.Group[i]==3){moving=i;break;}
            var again=moving>=0?PaperPocketSolver.Resume(new PaperTopology(part,creases),Corner(part,moving),eye):null;
            bool reverse=again!=null&&PaperPocketSolver.TryAngle(again,0,out var close,out float lo)&&lo<.1f&&Valid(paper,close)
                &&PaperPocketSolver.TryAngle(again,180,out var open,out float hi)&&hi>179.9f&&Valid(paper,open);
            Report($"Released pocket resumes in both directions, mirror {mirror}",reverse,ref ok,ref total);
        }
        Debug.Log($"Direct folding checks: {ok}/{total} passed.");
    }
    static bool Valid(PaperModel before,PaperModel after)
        =>FoldSolver.SeamsIntact(after)&&Mathf.Abs(before.Area()-after.Area())<.0004f;
    static bool Flat(PaperModel p)
    {
        var f=p.Faces[0];
        foreach(var g in p.Faces)foreach(var v in g.Vertices)
            if(Mathf.Abs(Vector3.Dot(v.Position-f.Vertices[0].Position,f.Normal))>.0001f)return false;
        return true;
    }
    static int Top(PaperModel p)
    {
        int best=0;for(int i=1;i<p.Faces.Count;i++)
            if(p.Faces[i].VisualOffset.y>p.Faces[best].VisualOffset.y)best=i;
        return best;
    }
    static PaperPicker.Hit CenterHit(PaperModel p)
    {
        var c=new Vector2(.5f,.5f);
        for(int i=0;i<p.Faces.Count;i++)foreach(var v in p.Faces[i].Vertices)
            if((v.UV-c).sqrMagnitude<1e-8f)return new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=i,Point=v.Position,UV=v.UV};
        return default;
    }
    static PaperPicker.Hit Corner(PaperModel p,int i)
    {
        var f=p.Faces[i];var best=f.Vertices[0];
        foreach(var v in f.Vertices)
            if((v.UV-new Vector2(.5f,.5f)).sqrMagnitude>(best.UV-new Vector2(.5f,.5f)).sqrMagnitude)best=v;
        return new PaperPicker.Hit{Type=PaperPicker.Kind.Corner,Face=i,Point=best.Position,UV=best.UV};
    }
    static void Report(string name,bool value,ref int ok,ref int total)
    {total++;if(value){ok++;Debug.Log(name+": OK");}else Debug.LogError(name+": FAILED");}
}
