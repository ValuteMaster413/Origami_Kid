using System;
using System.Collections.Generic;
using UnityEngine;

public enum OrigamiFigure { Heart, Penguin, Airplane, Fox }
public enum PaperInstructionAction
{
    MultiLayerFold, SingleLayerFold, InsideReverse, OutsideReverse,
    ExistingHinge, CornerFan, Pocket, PreliminaryBase, MuzzleTuck, AdjustLastAngle, FlipPaper
}

// Coordinates are material UV or paper-local units, NEVER camera/screen coords.
[Serializable]
public sealed class PaperInstructionFace
{
    public Vector3 visualOffset;
    public List<Vector2> uv=new List<Vector2>();
    public List<Vector3> position=new List<Vector3>();
}

[Serializable]
public sealed class PaperInstructionState
{
    public float layerSpacing;
    public List<Vector4> creases=new List<Vector4>();
    public List<PaperInstructionFace> faces=new List<PaperInstructionFace>();

    public static PaperInstructionState Capture(PaperModel model,IReadOnlyList<Vector4> marks)
    {
        var state=new PaperInstructionState{layerSpacing=model.LayerSpacing};
        if(marks!=null)for(int i=0;i<marks.Count;i++)state.creases.Add(marks[i]);
        foreach(var f in model.Faces)
        {
            var face=new PaperInstructionFace{visualOffset=f.VisualOffset};
            foreach(var v in f.Vertices){face.uv.Add(v.UV);face.position.Add(v.Position);}
            state.faces.Add(face);
        }
        return state;
    }

    // Useful for reference ghosts, comparing geometry and automated tests.
    public PaperModel ToModel()
    {
        var result=new List<PaperModel.Face>();
        foreach(var face in faces)
        {
            if(face.uv.Count!=face.position.Count||face.uv.Count<3)
                throw new InvalidOperationException("Invalid paper instruction polygon.");
            var vertices=new List<PaperModel.Vertex>();
            for(int i=0;i<face.uv.Count;i++)
                vertices.Add(new PaperModel.Vertex(face.uv[i],face.position[i]));
            result.Add(new PaperModel.Face(vertices,face.visualOffset));
        }
        return new PaperModel(result,layerSpacing);
    }
}

[Serializable]
public sealed class PaperInstructionCrease
{
    public Vector2 fromUV,toUV;
    // Angle between the material face normals. 0 = unfolded, 180 = flat fold.
    public float beforeAngle,afterAngle;
    public bool newlyMarked;
}

[Serializable]
public sealed class PaperInstructionStep
{
    public PaperInstructionAction action;
    public string controls;
    [TextArea(1,3)] public string instruction;
    public float angleBefore,angleAfter;
    // -1 down, +1 up, 0 not a vertical gesture.
    public int verticalDrag;
    public bool adjustableAngle;
    public bool hasGrabUV,hasTarget,hasAxis,hasSecondAxis;
    public int grabFace=-1;
    public Vector2 grabUV;
    public Vector3 grabPosition,targetPosition,axisOrigin,axisDirection,secondAxisOrigin,secondAxisDirection;
    public Vector3 viewPosition,viewForward,viewUp;
    public List<PaperInstructionCrease> activeCreases=new List<PaperInstructionCrease>();
    // Before is initialState (step 0) or previous step's afterState.
    // Avoid duplicating large paper snapshots.
    public PaperInstructionState afterState;
}

[CreateAssetMenu(menuName="Origami/Instruction",fileName="OrigamiInstruction")]
public sealed class PaperInstruction : ScriptableObject
{
    public int schemaVersion=2;
    public OrigamiFigure figure;
    public float paperSize;
    public bool coloredSideUp=true;
    public PaperInstructionState initialState;
    public List<PaperInstructionStep> steps=new List<PaperInstructionStep>();
    public PaperInstructionState BeforeStep(int index)
    {
        if(index<0||index>=steps.Count)throw new ArgumentOutOfRangeException(nameof(index));
        return index==0?initialState:steps[index-1].afterState;
    }
    public PaperInstructionState FinalState=>steps.Count==0?initialState:steps[steps.Count-1].afterState;
}
