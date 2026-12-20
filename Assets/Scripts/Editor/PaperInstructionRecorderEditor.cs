#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(PaperInstructionRecorder))]
public sealed class PaperInstructionRecorderEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var recorder=(PaperInstructionRecorder)target;
        using(new EditorGUI.DisabledScope(recorder.IsRecording))DrawDefaultInspector();
        if(!Application.isPlaying)
        {
            EditorGUILayout.HelpBox("Enter Play Mode to record an instruction. Select the figure first.",MessageType.Info);
            return;
        }
        if(!recorder.IsRecording)
        {
            if(GUILayout.Button("Start recording (reset paper)"))recorder.BeginRecording();
        }
        else
        {
            EditorGUILayout.LabelField("Recorded steps",recorder.StepCount.ToString());
            EditorGUILayout.HelpBox("Fold normally. Undo removes a recorded step. Save before leaving Play Mode.",MessageType.Info);
            if(recorder.StepCount>0)
            {
                EditorGUILayout.LabelField("Last step hint");
                recorder.LastHint=EditorGUILayout.TextArea(recorder.LastHint,GUILayout.MinHeight(55));
            }
            if(GUILayout.Button("Add flip step"))recorder.AddFlipStep();
            if(GUILayout.Button("Remove last flip (if any)"))recorder.RemoveLastFlip();
            using(new EditorGUI.DisabledScope(recorder.StepCount==0))
                if(GUILayout.Button("Save instruction asset"))recorder.SaveRecording();
            if(GUILayout.Button("Discard recording"))recorder.DiscardRecording();
        }
        if(recorder.IsRecording)Repaint();
    }
}
#endif
