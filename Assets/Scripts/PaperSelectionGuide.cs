using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Small runtime-only selection overlay; no Inspector references or colliders.
// Uses explicit material colours so URP does not need vertex-colour support.
internal sealed class PaperSelectionGuide
{
    readonly Transform paper;
    readonly Camera cam;
    readonly Material cyan,orange;
    readonly LineRenderer outline,feature,hinge;
    readonly List<LineRenderer> fanLines=new List<LineRenderer>();
    internal PaperSelectionGuide(Transform paper,Camera cam)
    {
        this.paper=paper;this.cam=cam;
        var shader=Shader.Find("Universal Render Pipeline/Unlit");
        if(!shader)shader=Shader.Find("Universal Render Pipeline/Lit");
        if(!shader)shader=Shader.Find("Sprites/Default");
        if(!shader)return;
        cyan=MakeMaterial(shader,new Color(.05f,.85f,1f));
        orange=MakeMaterial(shader,new Color(1f,.53f,.04f));
        outline=MakeLine("Selected paper panel",cyan);
        feature=MakeLine("Selected paper edge or corner",cyan);
        hinge=MakeLine("Selected paper hinge",orange);
        Hide();
    }
    static Material MakeMaterial(Shader shader,Color color)
    {
        var m=new Material(shader){hideFlags=HideFlags.DontSave};
        if(m.HasProperty("_BaseColor"))m.SetColor("_BaseColor",color);
        if(m.HasProperty("_Color"))m.SetColor("_Color",color);
        return m;
    }
    LineRenderer MakeLine(string name,Material material)
    {
        var go=new GameObject(name){hideFlags=HideFlags.DontSave};
        go.transform.SetParent(paper,false);
        var l=go.AddComponent<LineRenderer>();
        l.useWorldSpace=false;l.sharedMaterial=material;l.alignment=LineAlignment.View;
        l.startColor=l.endColor=Color.white;
        l.numCapVertices=4;l.numCornerVertices=3;
        l.shadowCastingMode=ShadowCastingMode.Off;l.receiveShadows=false;
        l.enabled=false;return l;
    }
    Vector3 Lift(PaperModel.Face f,float spacing)
    {
        var n=f.Normal;var center=PaperTopology.Center(f)+f.VisualOffset;
        if(Vector3.Dot(n,paper.InverseTransformPoint(cam.transform.position)-center)<0)n=-n;
        return f.VisualOffset+n*Mathf.Max(.0003f,spacing*.7f);
    }
    float LocalPixelSize(Vector3 p)
    {
        var world=paper.TransformPoint(p);
        var s=cam.WorldToScreenPoint(world);
        if(s.z<=0)return .001f;
        var next=cam.ScreenToWorldPoint(s+Vector3.right);
        return Mathf.Max(.00001f,paper.InverseTransformVector(next-world).magnitude);
    }
    static void Set(LineRenderer l,List<Vector3> pos,bool loop,float width)
    {
        if(!l)return;l.loop=loop;l.positionCount=pos.Count;l.SetPositions(pos.ToArray());
        l.startWidth=l.endWidth=width;l.enabled=pos.Count>1;
    }
    internal void Show(PaperModel model,PaperPicker.Hit hit,PaperHingeSolver.Plan plan,bool preview=false)
    {
        HideFan();
        if(!outline||!hit.Valid||hit.Face>=model.Faces.Count){Hide();return;}
        var f=model.Faces[hit.Face];
        var lift=Lift(f,model.LayerSpacing);
        float px=LocalPixelSize(PaperTopology.Center(f)+lift);
        var p=new List<Vector3>();foreach(var v in f.Vertices)p.Add(v.Position+lift);
        Set(outline,p,true,px*2f);
        feature.enabled=false;hinge.enabled=false;
        if(!preview&&hit.Type==PaperPicker.Kind.Edge)
            Set(feature,new List<Vector3>{hit.A+lift,hit.B+lift},false,px*4f);
        else if(!preview&&hit.Type==PaperPicker.Kind.Corner)
        {
            // A screen-facing ring at the selected vertex, not a clickable object.
            var right=paper.InverseTransformVector(cam.transform.right).normalized;
            var up=paper.InverseTransformVector(cam.transform.up).normalized;
            var eye=(paper.InverseTransformPoint(cam.transform.position)-hit.Point).normalized;
            var c=hit.Point+lift+eye*px*1.5f;
            var ring=new List<Vector3>();
            for(int i=0;i<20;i++)
            {float a=2*Mathf.PI*i/20;ring.Add(c+(right*Mathf.Cos(a)+up*Mathf.Sin(a))*px*6f);}
            Set(feature,ring,true,px*2f);
        }
        if(plan!=null&&plan.MovingFace<model.Faces.Count)
        {
            var o=Lift(model.Faces[plan.MovingFace],model.LayerSpacing);
            Set(hinge,new List<Vector3>{plan.Origin+o,plan.End+o},false,px*4f);
        }
    }
    internal void ShowFan(PaperModel model,PaperPicker.Hit hit,PaperCornerFan.Fan fan,bool preview=false)
    {
        // The anchored panel stays fixed, so the ring is valid through the drag.
        Show(model,hit,null,false);
        if(!outline||fan==null)return;
        var joints=fan.Active>=0?fan.Motions[fan.Active].Links:fan.Motions[0].Links;
        int n=0;
        foreach(var j in joints)
        {
            if(j.FaceA>=model.Faces.Count)continue;
            // Reconstruct the actual current crease direction from material UV.
            var f=model.Faces[j.FaceA];
            if(!PointOnFace(f,j.Seam.U,out var a)||!PointOnFace(f,j.Seam.V,out var b))continue;
            if(n>=fanLines.Count)fanLines.Add(MakeLine("Corner hinge",orange));
            var lift=Lift(f,model.LayerSpacing);float px=LocalPixelSize((a+b)*.5f+lift);
            Set(fanLines[n++],new List<Vector3>{a+lift,b+lift},false,px*3f);
        }
    }
    static bool PointOnFace(PaperModel.Face face,Vector2 uv,out Vector3 p)
    {
        for(int i=0;i<face.Vertices.Count;i++)
        {
            var a=face.Vertices[i];var b=face.Vertices[(i+1)%face.Vertices.Count];
            if(PaperTopology.MaterialDistanceSq(uv,a.UV,b.UV)>1e-9f)continue;
            var d=b.UV-a.UV;
            if(d.sqrMagnitude<1e-12f)continue;
            p=Vector3.Lerp(a.Position,b.Position,Mathf.Clamp01(Vector2.Dot(uv-a.UV,d)/d.sqrMagnitude));
            return true;
        }
        p=Vector3.zero;return false;
    }
    void HideFan(){foreach(var l in fanLines)if(l)l.enabled=false;}

    // The automatic target (most recently committed ordinary fold) is
    // highlighted by its real current crease intervals, not a hover hit.
    internal void ShowAxis(PaperTopology topology,Vector3 origin,Vector3 axis)
    {
        Hide();if(!outline||axis.sqrMagnitude<1e-10f)return;
        axis.Normalize();int n=0;var model=topology.Model;
        foreach(var seam in topology.Seams)
        {
            if(!seam.Crease||!seam.OnAxis(origin,axis))continue;
            var a=model.Faces[seam.A];var b=model.Faces[seam.B];
            var la=Lift(a,model.LayerSpacing);var lb=Lift(b,model.LayerSpacing);
            float za=cam.WorldToScreenPoint(paper.TransformPoint((seam.P+seam.Q)*.5f+la)).z;
            float zb=cam.WorldToScreenPoint(paper.TransformPoint((seam.R+seam.S)*.5f+lb)).z;
            var p=za<=zb?seam.P+la:seam.R+lb;var q=za<=zb?seam.Q+la:seam.S+lb;
            if(n>=fanLines.Count)fanLines.Add(MakeLine("Active fold",orange));
            Set(fanLines[n++],new List<Vector3>{p,q},false,LocalPixelSize((p+q)*.5f)*3.5f);
        }
    }

    internal void ShowSnap(PaperModel source,int face,PaperSnapSolver.Result snap)
    {
        Hide();
        if(!outline||!snap.Snapped||face<0||face>=source.Faces.Count)return;
        var f=source.Faces[face];var lift=Lift(f,source.LayerSpacing);
        float px=LocalPixelSize(snap.Target+lift);
        var eye=(paper.InverseTransformPoint(cam.transform.position)-snap.Target).normalized;
        var right=paper.InverseTransformVector(cam.transform.right).normalized;
        var up=paper.InverseTransformVector(cam.transform.up).normalized;
        var c=snap.Target+lift+eye*px*2f;
        var ring=new List<Vector3>();
        for(int i=0;i<24;i++)
        {
            float a=2*Mathf.PI*i/24;
            ring.Add(c+(right*Mathf.Cos(a)+up*Mathf.Sin(a))*px*6f);
        }
        Set(feature,ring,true,px*2f);
        Set(hinge,new List<Vector3>{snap.A+lift,snap.B+lift},false,px*2.5f);
    }

    internal void Hide()
    {
        HideFan();
        if(outline)outline.enabled=false;
        if(feature)feature.enabled=false;
        if(hinge)hinge.enabled=false;
    }
    internal void Dispose()
    {
        if(outline)Object.Destroy(outline.gameObject);
        if(feature)Object.Destroy(feature.gameObject);
        if(hinge)Object.Destroy(hinge.gameObject);
        foreach(var l in fanLines)if(l)Object.Destroy(l.gameObject);
        fanLines.Clear();
        if(cyan)Object.Destroy(cyan);if(orange)Object.Destroy(orange);
    }
}
