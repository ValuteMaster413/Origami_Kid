using System;
using UnityEngine;

// A saved author layout lives in Resources as JSON, not in PlayerPrefs.
// It is committed with the project and works in a standalone/Web build.
[Serializable]
internal sealed class PaperResultLayout
{
    public int direction; // 0 = automatic, otherwise the authored front (+/-1).
    public Vector2[] referenceSamples;
    public PaperResultMark[] marks;

    internal static PaperResultLayout Default(OrigamiFigure figure)
    {
        if(figure==OrigamiFigure.Penguin)
            return new PaperResultLayout{marks=new[]{
                new PaperResultMark(-.38f,1.18f),new PaperResultMark(.38f,1.18f)}};
        return new PaperResultLayout{marks=new[]{
            new PaperResultMark(-1.60f,.750f),new PaperResultMark(-1.345f,.750f),
            new PaperResultMark(-1.473f,.6013333f)}};
    }
    internal bool Valid(OrigamiFigure figure)
    {
        if(figure!=OrigamiFigure.Penguin&&figure!=OrigamiFigure.Fox)return false;
        int n=figure==OrigamiFigure.Penguin?2:3;
        if(marks==null||marks.Length!=n||direction< -1||direction>1)return false;
        if(referenceSamples!=null&&referenceSamples.Length!=0&&referenceSamples.Length!=81)return false;
        foreach(var m in marks)
        {
            if(m==null||!Finite(m.center.x)||!Finite(m.center.y)||
                !Finite(m.scale)||!Finite(m.angle)||m.scale<.20f||m.scale>3f)return false;
        }
        if(referenceSamples!=null)foreach(var p in referenceSamples)
            if(!Finite(p.x)||!Finite(p.y))return false;
        return true;
    }
    private static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);

    internal PaperResultLayout Copy()=>JsonUtility.FromJson<PaperResultLayout>(JsonUtility.ToJson(this));
}

[Serializable]
internal sealed class PaperResultMark
{
    public Vector2 center;
    public float scale=1f;
    public float angle;
    public PaperResultMark(float x,float y){center=new Vector2(x,y);}
}

[Serializable]
internal sealed class PaperResultLayouts
{
    internal const string ResourceName="OrigamiResultInkLayouts";
    public PaperResultLayout penguin,fox;

    private static PaperResultLayouts cache;
    internal static PaperResultLayouts All()
    {
        if(cache!=null)return cache;
        var asset=Resources.Load<TextAsset>(ResourceName);
        if(asset)
        {
            try{cache=JsonUtility.FromJson<PaperResultLayouts>(asset.text);}
            catch(Exception e){Debug.LogWarning("Result ink layout: "+e.Message);}
        }
        if(cache==null)cache=new PaperResultLayouts();
        return cache;
    }
    internal static PaperResultLayout Get(OrigamiFigure figure)
    {
        var all=All();
        var value=figure==OrigamiFigure.Penguin?all.penguin:all.fox;
        return value!=null&&value.Valid(figure)?value.Copy():PaperResultLayout.Default(figure);
    }
#if UNITY_EDITOR
    internal static void Save(OrigamiFigure figure,PaperResultLayout value)
    {
        if(value==null||!value.Valid(figure))throw new InvalidOperationException("Invalid drawing layout.");
        // Preserve the other figure even when this is the first save in a new session.
        var all=All();
        var updated=new PaperResultLayouts{penguin=all.penguin,fox=all.fox};
        if(figure==OrigamiFigure.Penguin)updated.penguin=value.Copy();else updated.fox=value.Copy();
        string dir=System.IO.Path.Combine(Application.dataPath,"Resources");
        System.IO.Directory.CreateDirectory(dir);
        string file=System.IO.Path.Combine(dir,ResourceName+".json");
        System.IO.File.WriteAllText(file,JsonUtility.ToJson(updated,true));
        UnityEditor.AssetDatabase.ImportAsset("Assets/Resources/"+ResourceName+".json",
            UnityEditor.ImportAssetOptions.ForceUpdate);
        cache=updated;
    }
#endif
    // Also works when Unity's Enter Play Mode Options skip domain reload.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetCache(){cache=null;}
}
