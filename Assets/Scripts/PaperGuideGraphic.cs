using UnityEngine.UI;

// Compatibility stub for Stage 22. Guide rendering is back in
// PaperInstructionPlayer.OnGUI; the Canvas never instantiates this component.
public sealed class PaperGuideGraphic : Graphic
{
    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
    }
}
