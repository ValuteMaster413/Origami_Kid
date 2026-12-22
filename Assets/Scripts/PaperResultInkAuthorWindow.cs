#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

// Editor-only authoring UI. No editor controls, file writes or editor
// dependencies are compiled into the Web player.
internal sealed class PaperResultInkAuthorWindow : EditorWindow
{
    private static PaperResultInkAuthorWindow instance;
    private PaperInstructionPlayer player;
    private PaperResultLayout layout;
    private OrigamiFigure figure;
    private int session,selected;
    private bool armed,dirty,previewPending;
    private double previewAt;
    private string status="Finish a penguin or fox in Play Mode, then load the result.";

    [MenuItem("Tools/Origami/Result Drawing Editor")]
    private static void Open()
    {
        var w=GetWindow<PaperResultInkAuthorWindow>("Origami drawings");
        w.minSize=new Vector2(315,370);
        w.Show();
    }
    private void OnEnable(){instance=this;}
    private void OnDisable()
    {
        if(instance==this)instance=null;
        if(dirty&&Current())player.EditorPreviewResultInk(null);
        player=null;layout=null;armed=previewPending=false;
    }

    private bool Current()
    {
        return EditorApplication.isPlaying&&player&&
            player.CurrentMode==PaperInstructionPlayer.Mode.Result&&player.ResultButtonsReady&&
            player.SessionId==session&&player.CurrentInstruction&&player.CurrentInstruction.figure==figure;
    }

    private bool Load()
    {
        if(dirty&&Current()&&!EditorUtility.DisplayDialog("Discard unsaved positions?",
            "Reload the saved layout for this result?","Reload","Cancel"))return false;
        var found=UnityEngine.Object.FindAnyObjectByType<PaperInstructionPlayer>();
        if(!EditorApplication.isPlaying||!found||found.CurrentMode!=PaperInstructionPlayer.Mode.Result||
            !found.ResultButtonsReady||!found.CurrentInstruction)
        {status="Complete a figure and wait for the result screen.";return false;}
        var value=found.CurrentInstruction.figure;
        if(value!=OrigamiFigure.Penguin&&value!=OrigamiFigure.Fox)
        {status="The editor is for penguin and fox. Airplane stars are already authored.";return false;}
        player=found;figure=value;session=player.SessionId;
        layout=PaperResultLayouts.Get(figure);
        if(layout.direction==0)
            PaperResultProjection.SetVisibleSide(player.GetComponent<PaperRenderer>(),player.Controller.InstructionModel,figure,layout);
        selected=0;armed=false;dirty=false;previewPending=false;
        Preview();
        status="Select a mark, choose Place, then click the paper in Game view.";
        return true;
    }

    private void Preview()
    {
        if(Current()&&layout!=null)
        {
            player.EditorPreviewResultInk(layout);
            if(SceneView.lastActiveSceneView)SceneView.lastActiveSceneView.Repaint();
        }
    }
    private void Changed(bool immediate)
    {
        dirty=true;
        if(immediate){previewPending=false;Preview();}
        else{previewPending=true;previewAt=EditorApplication.timeSinceStartup+.18;}
        Repaint();
    }

    private void SaveLayout()
    {
        if(!Current())return;
        try
        {
            // Capture the current, correctly assembled author's model as the
            // reference used for future projections. No scene changes are saved.
            if(!PaperResultProjection.CaptureReference(player.Controller.InstructionModel,figure,layout))
            {status="Could not capture reference. Keep an accurate completed figure.";return;}
            PaperResultLayouts.Save(figure,layout);
            dirty=false;armed=false;previewPending=false;Preview();
            status="Saved in Assets/Resources/OrigamiResultInkLayouts.json. Included in Web build.";
        }
        catch(System.Exception e){status="Save failed: "+e.Message;Debug.LogException(e);}
        Repaint();
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("Final figure drawings",EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("In Play Mode, complete the figure with a good grade. Turn its intended face toward the camera. Load the result, then place each mark directly on the paper.",MessageType.Info);
        if(GUILayout.Button("Load current result",GUILayout.Height(26)))Load();
        if(!Current()||layout==null)
        {
            if(player)
            {
                player=null;layout=null;armed=previewPending=dirty=false;
                status="Result changed. Load the new completed figure.";
            }
            EditorGUILayout.HelpBox(status,MessageType.None);
            return;
        }
        EditorGUILayout.Space();
        EditorGUILayout.LabelField(figure+(dirty?"  •  unsaved":""),EditorStyles.boldLabel);
        if(GUILayout.Button("Use currently visible side"))
        {
            if(PaperResultProjection.SetVisibleSide(player.GetComponent<PaperRenderer>(),
                player.Controller.InstructionModel,figure,layout))
            {armed=false;status="Drawing side selected.";Changed(true);}
        }
        var names=figure==OrigamiFigure.Penguin?new[]{"Eye 1","Eye 2"}:new[]{"Eye 1","Eye 2","Nose"};
        selected=Mathf.Clamp(selected,0,names.Length-1);
        int next=GUILayout.Toolbar(selected,names);
        if(next!=selected){selected=next;armed=false;}
        if(GUILayout.Button(armed?"Click the paper in Game view…":"Place "+names[selected],GUILayout.Height(30)))
        {
            armed=!armed;status=armed?"Click the desired centre on the paper in Game view.":"Placement cancelled.";
        }
        var m=layout.marks[selected];
        EditorGUI.BeginChangeCheck();
        float size=EditorGUILayout.Slider("Size",m.scale,.35f,2.4f);
        float angle=m.angle;
        if(figure==OrigamiFigure.Fox)angle=EditorGUILayout.Slider("Rotation",m.angle,-180f,180f);
        if(EditorGUI.EndChangeCheck())
        {
            m.scale=size;m.angle=angle;Changed(false);
        }
        EditorGUILayout.LabelField("Centre",$"{m.center.x:F3}, {m.center.y:F3}");
        EditorGUILayout.BeginHorizontal();
        if(GUILayout.Button("Reload saved"))Load();
        if(GUILayout.Button("Reset defaults"))
        {
            layout=PaperResultLayout.Default(figure);
            PaperResultProjection.SetVisibleSide(player.GetComponent<PaperRenderer>(),player.Controller.InstructionModel,figure,layout);
            selected=0;armed=false;status="Default positions restored; save to keep them.";Changed(true);
        }
        EditorGUILayout.EndHorizontal();
        if(GUILayout.Button("Save for build",GUILayout.Height(29)))SaveLayout();
        EditorGUILayout.HelpBox(status,MessageType.None);
    }

    internal static void Tick(PaperInstructionPlayer current)
    {
        var w=instance;
        if(!w||!w.Current()||w.player!=current||w.layout==null)return;
        if(w.previewPending&&EditorApplication.timeSinceStartup>=w.previewAt)
        {w.previewPending=false;w.Preview();}
        if(!w.armed)return;
        var keyboard=Keyboard.current;
        if(keyboard!=null&&keyboard.escapeKey.wasPressedThisFrame)
        {w.armed=false;w.status="Placement cancelled.";w.Repaint();return;}
        var mouse=Mouse.current;
        if(mouse==null||!mouse.leftButton.wasPressedThisFrame)return;
        var focused=focusedWindow;
        // A click in the authoring panel/Inspector must never place ink.
        if(!focused||focused.GetType().Name!="GameView")return;
        Vector2 cursor=mouse.position.ReadValue();
        if(current.BlocksCameraPointer(cursor))return;
        if(PaperResultProjection.Locate(current.GetComponent<PaperRenderer>(),
            current.Controller.InstructionModel,w.figure,w.layout,cursor,out var center,out var error))
        {
            w.layout.marks[w.selected].center=center;w.armed=false;
            w.status="Placed. Adjust size/rotation or select the next mark.";
            w.Changed(true);
        }
        else{w.status=error;w.Repaint();}
    }
}
#endif
