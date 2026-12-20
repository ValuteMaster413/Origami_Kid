using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

// Optional authoring component. It does nothing in a player build and
// never modifies the folding system or initializes a session by itself.
[DisallowMultipleComponent,RequireComponent(typeof(PaperController))]
public sealed class PaperInstructionRecorder : MonoBehaviour
{
    [SerializeField] private OrigamiFigure figure=OrigamiFigure.Heart;
    public OrigamiFigure Figure=>figure;
    public bool IsRecording=>recording;
    public int StepCount=>steps.Count;
    private bool recording;
    private OrigamiFigure recordedFigure;
    private float paperSize;
    private bool coloredSideUp;
    private PaperInstructionState initial;
    private readonly List<PaperInstructionStep> steps=new List<PaperInstructionStep>();

    [ContextMenu("Start recording (reset paper)")]
    public void BeginRecording()
    {
#if UNITY_EDITOR
        if(!Application.isPlaying){Debug.LogWarning("Enter Play Mode first.",this);return;}
        if(recording)
        {Debug.LogWarning("Save or discard the current instruction first.",this);return;}
        recordedFigure=figure;recording=true;
        // ResetPaper notifies this recorder with the actual pristine model.
        GetComponent<PaperController>().ResetPaper();
        Debug.Log("Recording "+recordedFigure+". Fold as usual; Undo removes the last recorded step.",this);
#endif
    }

    internal void OnPaperReset(PaperModel model,IReadOnlyList<Vector4> marks)
    {
        if(!recording)return;
        var renderer=GetComponent<PaperRenderer>();
        paperSize=renderer.PaperSize;coloredSideUp=renderer.ColoredSideUp;
        initial=PaperInstructionState.Capture(model,marks);
        steps.Clear();
    }

    internal void Record(PaperInstructionStep step,PaperModel before,PaperModel after,
        IReadOnlyList<Vector4> beforeMarks,IReadOnlyList<Vector4> afterMarks)
    {
        if(!recording||initial==null||before==null||after==null)return;
        if(step.action==PaperInstructionAction.AdjustLastAngle&&steps.Count>0)
        {
            // Carry forward the material anchor from the last recorded
            // operation; that point is now at its *current* folded position.
            var previous=steps.FindLast(x=>x.action!=PaperInstructionAction.FlipPaper);
            if(previous!=null)
            {
            if(previous.hasGrabUV&&PaperInstructionCapture.PointAtUV(before,previous.grabUV,out var p))
            {
                step.grabUV=previous.grabUV;step.hasGrabUV=true;step.grabPosition=p;
                step.grabFace=PaperInstructionCapture.FaceAtUV(before,step.grabUV);
                step.hasTarget=PaperInstructionCapture.PointAtUV(after,step.grabUV,out step.targetPosition);
            }
            step.hasAxis=previous.hasAxis;step.axisOrigin=previous.axisOrigin;step.axisDirection=previous.axisDirection;
            step.hasSecondAxis=previous.hasSecondAxis;step.secondAxisOrigin=previous.secondAxisOrigin;
            step.secondAxisDirection=previous.secondAxisDirection;
            }
        }
        step.controls=PaperInstructionCapture.Controls(step.action,step.adjustableAngle);
        step.instruction=PaperInstructionCapture.DefaultInstruction(step);
        step.activeCreases=PaperInstructionCapture.ChangedCreases(before,after,beforeMarks,afterMarks);
        step.afterState=PaperInstructionState.Capture(after,afterMarks);
        steps.Add(step);
    }

    internal void OnPaperUndo()
    {
        if(!recording)return;
        while(steps.Count>0&&steps[steps.Count-1].action==PaperInstructionAction.FlipPaper)steps.RemoveAt(steps.Count-1);
        if(steps.Count>0)steps.RemoveAt(steps.Count-1);
    }

    public string LastHint
    {
        get=>steps.Count==0?"":steps[steps.Count-1].instruction;
        set {if(recording&&steps.Count>0)steps[steps.Count-1].instruction=value;}
    }
    public void AddFlipStep()
    {
        if(!recording)return;
        var controller=GetComponent<PaperController>();
        if(controller.InstructionBusy)return;
        var state=controller.InstructionSnapshot();
        if(state==null)return;
        steps.Add(new PaperInstructionStep{action=PaperInstructionAction.FlipPaper,
            controls="MMB on paper",instruction="Turn the paper over to the other side.",afterState=state});
    }
    public void RemoveLastFlip()
    {
        if(recording&&steps.Count>0&&steps[steps.Count-1].action==PaperInstructionAction.FlipPaper)steps.RemoveAt(steps.Count-1);
    }
    // Save an independent asset while still in Play Mode. Assets survive
    // exiting Play Mode; scene fields edited in Play Mode do not.
    [ContextMenu("Save recording as asset")]
    public void SaveRecording()
    {
#if UNITY_EDITOR
        if(!Application.isPlaying||!recording||initial==null||steps.Count==0)
        {Debug.LogWarning("Record at least one fold in Play Mode before saving.",this);return;}
        string path=EditorUtility.SaveFilePanelInProject("Save origami instruction",
            recordedFigure+"Instruction","asset","Choose where to save the recorded instruction.");
        if(string.IsNullOrEmpty(path))return;
        // Never overwrite an earlier version of an instruction.
        path=AssetDatabase.GenerateUniqueAssetPath(path);
        var asset=ScriptableObject.CreateInstance<PaperInstruction>();
        asset.figure=recordedFigure;asset.paperSize=paperSize;asset.coloredSideUp=coloredSideUp;
        asset.initialState=initial;asset.steps=new List<PaperInstructionStep>(steps);
        try
        {
            AssetDatabase.CreateAsset(asset,path);
            AssetDatabase.SaveAssets();
            recording=false;
            EditorGUIUtility.PingObject(asset);
            Debug.Log($"Saved {steps.Count} steps: {path}",asset);
        }
        catch(Exception ex)
        {
            Debug.LogError("Could not save instruction: "+ex.Message,this);
            if(!AssetDatabase.Contains(asset))Destroy(asset);
        }
#endif
    }

    [ContextMenu("Discard recording")]
    public void DiscardRecording()
    {
        recording=false;initial=null;steps.Clear();
    }

#if UNITY_EDITOR
    private void OnGUI()
    {
        if(recording)
            GUI.Box(new Rect(12,Screen.height-46,245,34),$"REC  {recordedFigure}  |  {steps.Count} steps");
    }
#endif
}
