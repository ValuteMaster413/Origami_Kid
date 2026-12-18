using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.EventSystems;

[RequireComponent(typeof(PaperRenderer))]
public sealed class PaperController : MonoBehaviour
{
    [SerializeField] private Camera viewCamera;
    [SerializeField, Min(1)] private float edgeGrabPixels=24f;
    [SerializeField, Range(10,180)] private float foldAngle=180f;
    [SerializeField, Min(.001f)] private float minimumDrag=.035f;
    [SerializeField, Min(.01f)] private float fullAngleDrag=.35f;
    private PaperRenderer paperRenderer;
    private PaperModel model, preview;
    private readonly Stack<PaperModel> history=new Stack<PaperModel>();
    private bool dragging;
    private Vector3 grab, planeNormal, planeAnchor;
    private Vector2 mouseStart;
    private int seedFace;
    private bool allLayers;
    private Vector2 lastCursor;
    private bool sampled;
    public bool CanUndo => history.Count>0;
    private void Start(){paperRenderer=GetComponent<PaperRenderer>(); if(!viewCamera) viewCamera=Camera.main; ResetPaper();}
    private void Update()
    {
        var mouse=Mouse.current; var keyboard=Keyboard.current;
        if(keyboard!=null && keyboard.escapeKey.wasPressedThisFrame) Cancel();
        if(keyboard!=null && keyboard.zKey.wasPressedThisFrame && (keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed)) Undo();
        if(mouse==null || !viewCamera || model==null) return;
        if(mouse.middleButton.isPressed){if(dragging) Cancel(); return;}
        Vector2 cursor=mouse.position.ReadValue();
        if(mouse.leftButton.wasPressedThisFrame && !(EventSystem.current && EventSystem.current.IsPointerOverGameObject())) Begin(cursor);
        if(dragging && mouse.leftButton.isPressed) Preview(cursor);
        if(dragging && mouse.leftButton.wasReleasedThisFrame)
        {
            Preview(cursor);
            if(preview!=null){history.Push(model); model=preview;}
            dragging=false; preview=null; paperRenderer.Render(model);
        }
    }
    private void Begin(Vector2 cursor)
    {
        float best=edgeGrabPixels*edgeGrabPixels; float bestDepth=float.PositiveInfinity; bool found=false;
        for(int fi=0;fi<model.Faces.Count;fi++)
        { var f=model.Faces[fi]; for(int i=0;i<f.Vertices.Count;i++)
        {
            var a=f.Vertices[i]; var b=f.Vertices[(i+1)%f.Vertices.Count];
            bool boundary=false;
            for(int k=0;k<2;k++) for(int e=0;e<2;e++) boundary |= Mathf.Abs(a.UV[k]-e)<PaperModel.Epsilon && Mathf.Abs(b.UV[k]-e)<PaperModel.Epsilon;
            if(!boundary) continue;
            Vector3 sa=viewCamera.WorldToScreenPoint(transform.TransformPoint(a.Position+f.VisualOffset)), sb=viewCamera.WorldToScreenPoint(transform.TransformPoint(b.Position+f.VisualOffset));
            if(sa.z<=0 || sb.z<=0) continue;
            Vector2 d=(Vector2)(sb-sa); if(d.sqrMagnitude<.001f) continue;
            float t=Mathf.Clamp01(Vector2.Dot(cursor-(Vector2)sa,d)/d.sqrMagnitude);
            Vector2 closest=(Vector2)sa+t*d;
            float distance=(cursor-closest).sqrMagnitude;
            if(distance>best+.001f) continue;
            // Perspective-correct interpolation along the projected edge.
            float u=t*sa.z/((1-t)*sb.z+t*sa.z);
            var point=Vector3.Lerp(a.Position,b.Position,u);
            float depth=viewCamera.WorldToScreenPoint(transform.TransformPoint(point+f.VisualOffset)).z;
            if(found && Mathf.Abs(distance-best)<.001f && depth>=bestDepth) continue;
            if(IsOccluded(point+f.VisualOffset,fi)) continue;
            grab=point; best=distance; bestDepth=depth; found=true; seedFace=fi;
        }
        }
        if(!found) return;
        planeNormal=model.Faces[seedFace].Normal; planeAnchor=grab;
        allLayers=!(Keyboard.current!=null && (Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed));
        if(!Project(cursor,out var start)) return;
        mouseStart=cursor; pointerStart=start; dragging=true; preview=null; sampled=false;
    }
    private bool IsOccluded(Vector3 point,int own)
    {
        Vector3 world=transform.TransformPoint(point);
        var ray=viewCamera.ScreenPointToRay(viewCamera.WorldToScreenPoint(world));
        Vector3 start=transform.InverseTransformPoint(ray.origin);
        Vector3 dir=transform.InverseTransformDirection(ray.direction).normalized;
        float depth=Vector3.Dot(point-start,dir);
        for(int i=0;i<model.Faces.Count;i++)
        {
            if(i==own) continue;
            var f=model.Faces[i]; var n=f.Normal;
            float denom=Vector3.Dot(n,dir); if(Mathf.Abs(denom)<1e-6f) continue;
            float t=Vector3.Dot(n,f.Vertices[0].Position+f.VisualOffset-start)/denom;
            if(t<0 || t>=depth-0.00005f) continue;
            Vector3 hit=start+dir*t; bool inside=true;
            for(int j=0;j<f.Vertices.Count;j++)
            {
                Vector3 a=f.Vertices[j].Position+f.VisualOffset,b=f.Vertices[(j+1)%f.Vertices.Count].Position+f.VisualOffset;
                if(Vector3.Dot(Vector3.Cross(b-a,hit-a),n)<-1e-5f){inside=false;break;}
            }
            if(inside) return true;
        }
        return false;
    }
    private Vector3 pointerStart;
    private bool Project(Vector2 cursor,out Vector3 point)
    {
        var ray=viewCamera.ScreenPointToRay(cursor);
        var plane=new Plane(transform.TransformDirection(planeNormal),transform.TransformPoint(planeAnchor));
        // Near edge-on views make ray-plane intersection ill-conditioned.
        if (Mathf.Abs(Vector3.Dot(plane.normal, ray.direction)) >= .025f &&
            plane.Raycast(ray,out float distance) && distance <= viewCamera.farClipPlane)
        {
            point=transform.InverseTransformPoint(ray.GetPoint(distance));
            return true;
        }
        point=default; return false;
    }
    private void Preview(Vector2 cursor)
    {
        if(sampled && (cursor-lastCursor).sqrMagnitude<0.25f) return;
        sampled=true; lastCursor=cursor;
        if(!Project(cursor,out var pointer)) return;
        Vector3 delta=pointer-pointerStart; delta=Vector3.ProjectOnPlane(delta,planeNormal);
        if(delta.magnitude<minimumDrag || (cursor-mouseStart).sqrMagnitude<9){ClearPreview();return;}
        // A crease must remain inside the material. Limit extreme projected drags.
        delta = Vector3.ClampMagnitude(delta, paperRenderer.PaperSize * 2f);
        Vector3 target=grab+delta, origin=(grab+target)*.5f;
        Vector3 side=-delta.normalized;
        // Orient rotation so the moving edge initially rises toward the camera-facing side.
        Vector3 up=planeNormal;
        if(Vector3.Dot(up,transform.InverseTransformPoint(viewCamera.transform.position)-planeAnchor)<0) up=-up;
        Vector3 axis=Vector3.Cross(side,up).normalized;
        float angle=foldAngle*Mathf.Clamp01(delta.magnitude/fullAngleDrag);
        if(FoldSolver.TryConnectedFold(model,seedFace,grab,origin,axis,side,angle,allLayers,out var candidate))
        {preview=candidate;paperRenderer.Render(preview);}
        // Keep the last valid visible fold when the requested crease is impossible.
    }
    private void ClearPreview(){if(preview!=null){preview=null;paperRenderer.Render(model);}}
    public void Cancel(){dragging=false;ClearPreview();}
    public void Undo(){if(dragging){Cancel();return;} if(history.Count==0)return;model=history.Pop();paperRenderer.Render(model);}
    public void ResetPaper(){if(!paperRenderer)paperRenderer=GetComponent<PaperRenderer>(); dragging=false;preview=null;history.Clear();model=new PaperModel(paperRenderer.PaperSize,paperRenderer.LayerSpacing);paperRenderer.Render(model);}
    private void OnApplicationFocus(bool focus){if(!focus && dragging)Cancel();}
}
