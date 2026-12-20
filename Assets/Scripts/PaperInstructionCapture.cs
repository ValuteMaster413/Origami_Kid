using System.Collections.Generic;
using UnityEngine;

// Reads immutable simulation geometry. Does not change the model, marks,
// layer ordering, history, solver parameters or paper transforms.
internal static class PaperInstructionCapture
{
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;

    static bool TrySurfaceUV(PaperModel.Face face,Vector3 position,out Vector2 uv)
    {
        uv=default;
        if(!PaperCreases.TryMap(face,out var map))return false;
        Vector3 d=position-map.P;
        float a=Vector3.Dot(map.U,map.U),b=Vector3.Dot(map.U,map.V),
              c=Vector3.Dot(map.V,map.V),x=Vector3.Dot(map.U,d),y=Vector3.Dot(map.V,d);
        float det=a*c-b*b;
        if(det<1e-16f)return false;
        uv=map.UV+new Vector2((c*x-b*y)/det,(a*y-b*x)/det);
        return (map.Map(uv)-position).sqrMagnitude<PaperTopology.Join*PaperTopology.Join*4&&
            PaperCreases.Inside(face,uv);
    }

    static float InteriorMargin(PaperModel.Face face,Vector2 uv)
    {
        var v=face.Vertices;float winding=0;
        for(int i=0;i<v.Count;i++)winding+=Cross(v[i].UV,v[(i+1)%v.Count].UV);
        if(Mathf.Abs(winding)<1e-12f)return float.NegativeInfinity;
        float sign=Mathf.Sign(winding),margin=float.PositiveInfinity;
        for(int i=0;i<v.Count;i++)
        {
            var a=v[i].UV;var edge=v[(i+1)%v.Count].UV-a;
            if(edge.sqrMagnitude<1e-14f)continue;
            margin=Mathf.Min(margin,sign*Cross(edge.normalized,uv-a));
        }
        return margin;
    }

    internal static int FaceAtUV(PaperModel model,Vector2 uv)
    {
        int best=-1;float margin=-PaperModel.Epsilon*2f;
        for(int i=0;i<model.Faces.Count;i++)
        {
            float d=InteriorMargin(model.Faces[i],uv);
            if(d>=margin){margin=d;best=i;}
        }
        return best;
    }

    internal static bool PointAtUV(PaperModel model,Vector2 uv,out Vector3 position)
    {
        position=default;int face=FaceAtUV(model,uv);
        if(face<0||!PaperCreases.TryMap(model.Faces[face],out var map))return false;
        position=map.Map(uv);return true;
    }

    internal static void SetGrab(PaperInstructionStep step,PaperModel before,
        PaperModel after,int face,Vector3 position)
    {
        step.grabFace=face;step.grabPosition=position;
        Vector2 uv=default;
        bool mapped=face>=0&&face<before.Faces.Count&&
            TrySurfaceUV(before.Faces[face],position,out uv);
        // Some snap targets belong to a neighbouring coplanar polygon.
        // Look there only when the picked material face cannot map the point.
        if(!mapped)
        {
            uv=default;
            for(int i=0;i<before.Faces.Count;i++)
                if(TrySurfaceUV(before.Faces[i],position,out uv))
                {step.grabFace=i;mapped=true;break;}
        }
        if(!mapped)return;
        // Keep UVs on the physical sheet despite floating point drift.
        step.grabUV=new Vector2(Mathf.Clamp01(uv.x),Mathf.Clamp01(uv.y));
        step.hasGrabUV=true;
        step.hasTarget=PointAtUV(after,step.grabUV,out step.targetPosition);
    }

    static bool Marked(IReadOnlyList<Vector4> marks,Vector2 a,Vector2 b)
    {
        if(marks==null)return false;
        var mid=(a+b)*.5f;var axis=(b-a).normalized;
        foreach(var m in marks)
        {
            var u=new Vector2(m.x,m.y);var v=new Vector2(m.z,m.w);
            if(Mathf.Abs(Cross(axis,(v-u).normalized))>PaperModel.Epsilon*4f)continue;
            if(PaperTopology.MaterialDistanceSq(mid,u,v)<=PaperModel.Epsilon*PaperModel.Epsilon*4f)return true;
        }
        return false;
    }

    static int FormerFace(PaperModel before,PaperModel.Face afterFace,Vector2 midpoint)
    {
        // Sample slightly IN each material polygon, not directly on the
        // crease where two different material faces can contain the UV.
        Vector2 center=Vector2.zero;
        foreach(var v in afterFace.Vertices)center+=v.UV;
        center/=afterFace.Vertices.Count;
        return FaceAtUV(before,Vector2.Lerp(midpoint,center,.01f));
    }

    internal static List<PaperInstructionCrease> ChangedCreases(PaperModel before,
        PaperModel after,IReadOnlyList<Vector4> oldMarks,IReadOnlyList<Vector4> newMarks)
    {
        var result=new List<PaperInstructionCrease>();
        var topology=new PaperTopology(after,newMarks);
        foreach(var seam in topology.Seams)
        {
            if(PaperTopology.Boundary(seam.U,seam.V))continue;
            var a=after.Faces[seam.A];var b=after.Faces[seam.B];
            var mid=(seam.U+seam.V)*.5f;
            int fa=FormerFace(before,a,mid),fb=FormerFace(before,b,mid);
            float oldAngle=fa<0||fb<0?0:Vector3.Angle(before.Faces[fa].Normal,before.Faces[fb].Normal);
            float newAngle=Vector3.Angle(a.Normal,b.Normal);
            bool newMark=Marked(newMarks,seam.U,seam.V)&&!Marked(oldMarks,seam.U,seam.V);
            if(!newMark&&Mathf.Abs(newAngle-oldAngle)<.25f)continue;
            result.Add(new PaperInstructionCrease{fromUV=seam.U,toUV=seam.V,
                beforeAngle=oldAngle,afterAngle=newAngle,newlyMarked=newMark});
        }
        return result;
    }

    internal static bool IsSelectedAngleAction(PaperInstructionAction action)
        => action==PaperInstructionAction.ExistingHinge||action==PaperInstructionAction.CornerFan||
           action==PaperInstructionAction.Pocket||action==PaperInstructionAction.PreliminaryBase;

    internal static string SelectionInstruction(PaperInstructionStep step)
    {
        // Older ExistingHinge recordings used up=opening. The unified
        // ordinary hinge now uses up=increasing angle, like the last fold.
        int direction=step.action==PaperInstructionAction.ExistingHinge?
            (step.angleAfter>step.angleBefore+.05f?1:step.angleAfter<step.angleBefore-.05f?-1:0):step.verticalDrag;
        string drag=direction>0?"up":direction<0?"down":"vertically";
        return "Alt + click the highlighted part. Release LMB; keep Alt held and move "+drag+".";
    }

    internal static string Controls(PaperInstructionAction action,bool adjustAngle)
    {
        switch(action)
        {
            case PaperInstructionAction.MultiLayerFold: return adjustAngle?"LMB, then Alt":"LMB";
            case PaperInstructionAction.SingleLayerFold: return adjustAngle?"Shift + LMB, then Alt":"Shift + LMB";
            case PaperInstructionAction.InsideReverse: return "Ctrl + LMB";
            case PaperInstructionAction.OutsideReverse: return "Ctrl + Shift + LMB";
            case PaperInstructionAction.MuzzleTuck: return "Ctrl + Alt + LMB";
            case PaperInstructionAction.AdjustLastAngle: return "Alt + move";
            case PaperInstructionAction.FlipPaper: return "MMB on paper";
            default: return "Alt + click, then Alt + move";
        }
    }

    internal static string DefaultInstruction(PaperInstructionStep step)
    {
        string drag=step.verticalDrag>0?"up":step.verticalDrag<0?"down":"vertically";
        switch(step.action)
        {
            case PaperInstructionAction.MultiLayerFold:
            case PaperInstructionAction.SingleLayerFold:
                return step.adjustableAngle?"Fold along the marked line, then hold Alt to adjust the angle.":
                    "Fold the highlighted part towards the target.";
            case PaperInstructionAction.InsideReverse: return "Fold the highlighted part inward.";
            case PaperInstructionAction.OutsideReverse: return "Fold the highlighted part outward.";
            case PaperInstructionAction.MuzzleTuck: return "Drag "+drag+" to tuck or reopen the middle pocket.";
            case PaperInstructionAction.AdjustLastAngle: return "Hold Alt and move the mouse "+drag+" to adjust the active fold.";
            default: return SelectionInstruction(step);
        }
    }
}
