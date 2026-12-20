using UnityEngine;

// Material colours only. The physical sheet and fold solvers never depend on these.
public enum PaperColor { Pink, Blue, Green, Orange }

public static class PaperPalette
{
    public static Color Get(PaperColor color)
    {
        switch(color)
        {
            case PaperColor.Blue: return new Color32(125,190,232,255);
            case PaperColor.Green: return new Color32(151,200,119,255);
            case PaperColor.Orange: return new Color32(244,161,82,255);
            default: return new Color32(238,151,183,255);
        }
    }
}
