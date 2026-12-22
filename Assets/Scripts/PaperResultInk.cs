using UnityEngine;

// The artwork is painted onto the actual paper surface materials, not on
// additional geometry. UV is the original sheet coordinate even after folding.
// The paper's own depth test, layer order, material tint and camera are reused.
internal sealed class PaperResultInk : System.IDisposable
{
    private const int Resolution=1024;
    private static readonly int BaseMap=Shader.PropertyToID("_BaseMap");
    private static readonly int MainTex=Shader.PropertyToID("_MainTex");
    private static readonly int BaseMapST=Shader.PropertyToID("_BaseMap_ST");
    private static readonly int MainTexST=Shader.PropertyToID("_MainTex_ST");
    private static readonly int BaseColor=Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId=Shader.PropertyToID("_Color");
    private static readonly Vector4 IdentityST=new Vector4(1,1,0,0);
    private MeshRenderer surface;
    private PaperRenderer paper;
    private readonly Texture2D[] textures=new Texture2D[2];
    private readonly MaterialPropertyBlock[] previousBlocks=new MaterialPropertyBlock[2];
    private readonly bool[] applied=new bool[2];
    private Material[] previousMaterials;
    private readonly Material[] fallbackMaterials=new Material[2];
    private bool visible;

    // Keep the Stage 31 signature so no controller/player changes are needed.
    // overrideMaterial belonged to the old floating ink mesh and is unused.
    internal void Show(PaperRenderer target,PaperModel model,OrigamiFigure figure,Material overrideMaterial,PaperResultLayout customLayout=null)
    {
        Clear();
        if(!target||model==null)return;
        if(figure==OrigamiFigure.Heart)return;
        paper=target;surface=target.GetComponent<MeshRenderer>();
        if(!surface||surface.sharedMaterials.Length<2)
        {
            Debug.LogWarning("Result ink: paper surface or its two material slots are missing.",target);
            Clear();return;
        }

        string detail="original airplane markings";
        if(figure==OrigamiFigure.Airplane)
        {
            // The previous airplane implementation is confirmed working.
            if(PaperResultInkData.AirplaneFront.Length>0)textures[0]=Bake(PaperResultInkData.AirplaneFront,figure+" front ink");
            if(PaperResultInkData.AirplaneBack.Length>0)textures[1]=Bake(PaperResultInkData.AirplaneBack,figure+" back ink");
        }
        else
        {
            if(!PaperResultProjection.TryPaint(target,model,figure,Resolution,out var masks,out detail,customLayout))
            {
                Debug.LogWarning("Result ink projection: "+detail,target);Clear();return;
            }
            for(int i=0;i<2;i++)
                if(masks[i]!=null)textures[i]=BakeMask(masks[i],figure+(i==0?" front ink":" back ink"));
        }
        SetVisible(true);
        Debug.Log($"Result ink: {figure}; front applied={applied[0]}, back applied={applied[1]}; {detail}.", target);
    }

    private static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;

    private static Texture2D Bake(Vector2[] triangles,string textureName)
    {
        int n=Resolution;
        // A 4-bit sample mask unions every triangle at subpixel level.
        // This avoids seams between neighbouring triangles in the circles,
        // curves and stars, and anti-aliases the outer edge.
        var masks=new byte[n*n];
        for(int i=0;i+2<triangles.Length;i+=3)
        {
            Vector2 a=triangles[i]*n,b=triangles[i+1]*n,c=triangles[i+2]*n;
            float winding=Cross(b-a,c-a);
            if(Mathf.Abs(winding)<1e-8f)continue;
            if(winding<0){Vector2 tmp=b;b=c;c=tmp;}
            int x0=Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.x,Mathf.Min(b.x,c.x))),0,n-1);
            int x1=Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.x,Mathf.Max(b.x,c.x))),0,n-1);
            int y0=Mathf.Clamp(Mathf.FloorToInt(Mathf.Min(a.y,Mathf.Min(b.y,c.y))),0,n-1);
            int y1=Mathf.Clamp(Mathf.CeilToInt(Mathf.Max(a.y,Mathf.Max(b.y,c.y))),0,n-1);
            Vector2 ab=b-a,bc=c-b,ca=a-c;
            for(int y=y0;y<=y1;y++)
            for(int x=x0;x<=x1;x++)
            {
                int index=y*n+x;
                int mask=masks[index];
                if(mask==15)continue;
                for(int s=0;s<4;s++)
                {
                    int bit=1<<s;
                    if((mask&bit)!=0)continue;
                    var p=new Vector2(x+((s&1)==0?.25f:.75f),y+((s&2)==0?.25f:.75f));
                    if(Cross(ab,p-a)>=-1e-5f&&Cross(bc,p-b)>=-1e-5f&&Cross(ca,p-c)>=-1e-5f)
                        mask|=bit;
                }
                masks[index]=(byte)mask;
            }
        }
        return BakeMask(masks,textureName);
    }

    private static Texture2D BakeMask(byte[] masks,string textureName)
    {
        int n=Resolution;
        var pixels=new Color32[n*n];
        for(int i=0;i<pixels.Length;i++)
        {
            int m=masks[i];
            int count=(m&1)+((m>>1)&1)+((m>>2)&1)+((m>>3)&1);
            byte v=(byte)(255-(245*count+2)/4);
            pixels[i]=new Color32(v,v,v,255);
        }
        // Texture coordinates in Unity begin at the bottom-left, which
        // matches the y*n+x indexing above. Mipmaps keep distant lines stable.
        var texture=new Texture2D(n,n,TextureFormat.RGBA32,true,false)
        {name=textureName,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
        texture.SetPixels32(pixels);
        texture.Apply(true,true);
        return texture;
    }

    private static bool SupportsInk(Material m)
    {return m&&(m.HasProperty(BaseMap)||m.HasProperty(MainTex));}

    private void Apply()
    {
        if(!surface)return;
        previousMaterials=surface.sharedMaterials;
        var materials=(Material[])previousMaterials.Clone();
        bool changedMaterials=false;
        for(int i=0;i<2;i++)
        {
            if(!textures[i])continue;
            var m=materials[i];
            if(SupportsInk(m))continue;
            // A pure solid-colour shader cannot sample a mask. Prefer a
            // texture-capable shader already used by the paper (Web safe).
            Material source=null;
            foreach(var candidate in previousMaterials)
                if(SupportsInk(candidate)){source=candidate;break;}
            if(source)fallbackMaterials[i]=new Material(source);
            else
            {
                var shader=Shader.Find("Universal Render Pipeline/Unlit");
                if(!shader)shader=Shader.Find("Universal Render Pipeline/Lit");
                if(shader)fallbackMaterials[i]=new Material(shader);
            }
            if(!SupportsInk(fallbackMaterials[i]))
            {
                Debug.LogWarning("Result ink: paper material has no supported texture property. Use URP/Lit or URP/Unlit.",paper);
                continue;
            }
            materials[i]=fallbackMaterials[i];changedMaterials=true;
        }
        if(changedMaterials)surface.sharedMaterials=materials;
        for(int i=0;i<2;i++)
        {
            if(!textures[i]||!SupportsInk(materials[i]))continue;
            var m=materials[i];
            var saved=new MaterialPropertyBlock();
            surface.GetPropertyBlock(saved,i);
            previousBlocks[i]=saved;
            var ink=new MaterialPropertyBlock();
            surface.GetPropertyBlock(ink,i);
            // Preserve the paper's existing colour override, including which
            // side is coloured. The texture just multiplies it by the ink.
            if(m.HasProperty(BaseMap))
            {
                ink.SetTexture(BaseMap,textures[i]);
                ink.SetVector(BaseMapST,IdentityST);
            }
            if(m.HasProperty(MainTex))
            {
                ink.SetTexture(MainTex,textures[i]);
                ink.SetVector(MainTexST,IdentityST);
            }
            if(fallbackMaterials[i]&&paper)
            {
                Color tint=(i==0)==paper.ColoredSideUp?PaperPalette.Get(paper.SelectedColor):Color.white;
                if(m.HasProperty(BaseColor))ink.SetColor(BaseColor,tint);
                if(m.HasProperty(ColorId))ink.SetColor(ColorId,tint);
            }
            surface.SetPropertyBlock(ink,i);
            applied[i]=true;
        }
    }

    private void Restore()
    {
        if(surface)
        {
            if(previousMaterials!=null)
                surface.sharedMaterials=previousMaterials;
            for(int i=0;i<2;i++)
                if(applied[i])
                    surface.SetPropertyBlock(previousBlocks[i]!=null&&!previousBlocks[i].isEmpty?previousBlocks[i]:null,i);
        }
        previousMaterials=null;
        for(int i=0;i<2;i++)
        {
            previousBlocks[i]=null;applied[i]=false;
            if(fallbackMaterials[i])Object.Destroy(fallbackMaterials[i]);
            fallbackMaterials[i]=null;
        }
    }

    internal void SetVisible(bool value)
    {
        if(value==visible)return;
        if(value)
        {
            if(!surface||(!textures[0]&&!textures[1]))return;
            visible=true;Apply();
        }
        else{visible=false;Restore();}
    }

    internal void Clear()
    {
        SetVisible(false);
        for(int i=0;i<2;i++)
        {
            if(textures[i])Object.Destroy(textures[i]);
            textures[i]=null;
        }
        surface=null;paper=null;
    }
    public void Dispose()=>Clear();
}
