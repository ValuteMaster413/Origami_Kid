using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public sealed class PaperRenderer : MonoBehaviour
{
    [SerializeField, Min(.01f)] private float paperSize = 2f;
    [SerializeField, Min(.0001f)] private float thickness = .003f;
    [SerializeField] private Material frontMaterial, backMaterial, edgeMaterial;
    [SerializeField] private Material outlineMaterial;
    [SerializeField, Min(0)] private float outlineWidth = .0015f;
    [Header("Paper colour")]
    [SerializeField] private PaperColor paperColor=PaperColor.Pink;
    [SerializeField] private bool coloredSideUp=true;
    private Material outlineFallback;
    private MeshRenderer surfaceRenderer;
    private MaterialPropertyBlock colorBlock;
    private PaperColor appliedColor;
    private bool appliedSide,colorsApplied;
    private static readonly int BaseColorId=Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId=Shader.PropertyToID("_Color");

    public PaperColor SelectedColor=>paperColor;
    public bool ColoredSideUp=>coloredSideUp;

    // Ready for Unity UI buttons/dropdown. No mesh rebuild or geometry changes.
    public void SetPaperColor(PaperColor value)
    {paperColor=value;ApplyPaperColors();}
    public void SetPaperColorIndex(int index)
    {SetPaperColor((PaperColor)Mathf.Clamp(index,0,3));}
    public void SetColoredSideUp(bool value)
    {coloredSideUp=value;ApplyPaperColors();}
    public void SetPink()=>SetPaperColor(PaperColor.Pink);
    public void SetBlue()=>SetPaperColor(PaperColor.Blue);
    public void SetGreen()=>SetPaperColor(PaperColor.Green);
    public void SetOrange()=>SetPaperColor(PaperColor.Orange);

    private void ApplyPaperColors()
    {
        if(!surfaceRenderer)return;
        var materials=surfaceRenderer.sharedMaterials;
        if(materials.Length<2)return;
        if(colorBlock==null)colorBlock=new MaterialPropertyBlock();
        Color tint=PaperPalette.Get(paperColor);
        for(int i=0;i<2;i++)
        {
            if(!materials[i])continue;
            Color color=(i==0)==coloredSideUp?tint:Color.white;
            colorBlock.Clear();
            surfaceRenderer.GetPropertyBlock(colorBlock,i);
            if(materials[i].HasProperty(BaseColorId))colorBlock.SetColor(BaseColorId,color);
            if(materials[i].HasProperty(ColorId))colorBlock.SetColor(ColorId,color);
            surfaceRenderer.SetPropertyBlock(colorBlock,i);
        }
        colorsApplied=true;appliedColor=paperColor;appliedSide=coloredSideUp;
    }

    private void Update()
    {
        // Also react to Inspector edits in Play Mode, without touching shared
        // material assets or recolouring outline/edge submeshes.
        if(!colorsApplied||appliedColor!=paperColor||appliedSide!=coloredSideUp)ApplyPaperColors();
    }
    private IReadOnlyList<Vector4> creases = new List<Vector4>();
    [SerializeField, Min(0)] private float creaseWidth = .0008f;
    public void SetCreases(IReadOnlyList<Vector4> value) { creases=value; }
    private Mesh mesh;
    private Material fallback;
    public float PaperSize => paperSize;
    public float LayerSpacing => thickness * 1.08f;
    private void Awake()
    {
        mesh = new Mesh { name = "Paper visual mesh", indexFormat = IndexFormat.UInt32 };
        mesh.MarkDynamic();
        GetComponent<MeshFilter>().sharedMesh = mesh;
        if (!frontMaterial || !backMaterial || !edgeMaterial)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader) fallback = new Material(shader) { color = new Color(.95f,.9f,.8f) };
        }
        if (!outlineMaterial) { var shader = Shader.Find("Universal Render Pipeline/Lit"); if(shader) outlineFallback = new Material(shader) { color = new Color(.32f,.28f,.23f) }; }
        surfaceRenderer=GetComponent<MeshRenderer>();
        surfaceRenderer.sharedMaterials = new[] {frontMaterial ? frontMaterial : fallback, backMaterial ? backMaterial : fallback, edgeMaterial ? edgeMaterial : fallback, outlineMaterial ? outlineMaterial : outlineFallback};
        Render(new PaperModel(paperSize,LayerSpacing));
        ApplyPaperColors();
    }
    public void Render(PaperModel model)
    {
        var vertices = new List<Vector3>(); var uv = new List<Vector2>();
        var indices = new[] {new List<int>(),new List<int>(),new List<int>(),new List<int>()};
        int Add(Vector3 p, Vector2 t) { int i=vertices.Count; vertices.Add(p); uv.Add(t); return i; }
        // Permanent material marks plus the bent interfaces currently visible
        // in a preview. Merge coincident intervals before rasterizing them.
        var renderedMarks=new List<Vector4>();
        if(creaseWidth>0)renderedMarks=PaperCreases.Merge(creases,null);
        if(outlineWidth>0)
        {
            var topology=new PaperTopology(model,null);
            foreach(var seam in topology.Seams)
                if(seam.Crease)PaperCreases.Add(renderedMarks,seam.U,seam.V);
        }
        float stripWidth=Mathf.Max(creaseWidth,outlineWidth)/Mathf.Max(.01f,paperSize);
        foreach(var f in model.Faces)
        {
            var v=f.Vertices; var offset=f.Normal*(thickness*.5f);
            for(int side=0;side<2;side++)
            {
                int start=vertices.Count;
                foreach(var p in v) Add(p.Position+f.VisualOffset+(side==0?offset:-offset),p.UV);
                for(int i=1;i<v.Count-1;i++)
                    if(side==0) indices[0].AddRange(new[]{start,start+i,start+i+1});
                    else indices[1].AddRange(new[]{start,start+i+1,start+i});
            }
            if(stripWidth>0&&PaperCreases.TryMap(f,out var map))
            foreach(var mark in renderedMarks)
            {
                var polygon=PaperCreases.ClipStrip(f,new Vector2(mark.x,mark.y),new Vector2(mark.z,mark.w),stripWidth);
                if(polygon==null)continue;
                // The clipped strip lies inside this polygon. Adjacent flat
                // polygons draw complementary halves instead of overlapping
                // full ribbons or dropping a mark because of rounding.
                float orientation=0;
                for(int k=1;k<polygon.Count-1;k++)
                    orientation+=Vector3.Dot(Vector3.Cross(map.Map(polygon[k])-map.Map(polygon[0]),
                        map.Map(polygon[k+1])-map.Map(polygon[0])),f.Normal);
                if(Mathf.Abs(orientation)<1e-12f)continue;
                bool front=orientation>0;
                for(int side=0;side<2;side++)
                {
                    var lift=f.VisualOffset+f.Normal*(thickness*.5f+.00003f)*(side==0?1:-1);
                    int j=vertices.Count;foreach(var p in polygon)Add(map.Map(p)+lift,p);
                    for(int k=1;k<polygon.Count-1;k++)
                        if(front==(side==0))indices[3].AddRange(new[]{j,j+k,j+k+1});
                        else indices[3].AddRange(new[]{j,j+k+1,j+k});
                }
            }
            for(int i=0;i<v.Count;i++)
            {
                var a=v[i]; var b=v[(i+1)%v.Count];
                bool boundary=false;
                for(int k=0;k<2;k++) for(int e=0;e<2;e++)
                    boundary |= Mathf.Abs(a.UV[k]-e)<PaperModel.Epsilon && Mathf.Abs(b.UV[k]-e)<PaperModel.Epsilon;
                // Physical outer edge only. All inner creases are rendered
                // by the single clipped-ribbon pass above.
                if(!boundary)continue;
                var segments=new List<Vector2>{new Vector2(0,1)};
                // Thin inward ribbons, depth tested.
                if(outlineWidth>0)
                {
                    foreach(var segment in segments)
                    {
                    var aa=PaperModel.Vertex.Lerp(a,b,segment.x); var bb=PaperModel.Vertex.Lerp(a,b,segment.y);
                    var inward=Vector3.Cross(f.Normal,(b.Position-a.Position).normalized)*outlineWidth;
                    for(int side=0;side<2;side++)
                    {
                        var lift=f.Normal*(thickness*.5f+.000015f)*(side==0?1:-1);
                        var x=aa.Position+f.VisualOffset+lift; var y=bb.Position+f.VisualOffset+lift;
                        int r=vertices.Count; Add(x,aa.UV); Add(y,bb.UV); Add(y+inward,bb.UV); Add(x+inward,aa.UV);
                        if(side==0) indices[3].AddRange(new[]{r,r+1,r+2,r,r+2,r+3});
                        else indices[3].AddRange(new[]{r,r+2,r+1,r,r+3,r+2});
                    }
                    }
                }
                // Only original sheet boundary, not internal creases.
                if(!boundary) continue;
                int s=vertices.Count;
                Add(a.Position+f.VisualOffset-offset,a.UV); Add(b.Position+f.VisualOffset-offset,b.UV);
                Add(b.Position+f.VisualOffset+offset,b.UV); Add(a.Position+f.VisualOffset+offset,a.UV);
                indices[2].AddRange(new[]{s,s+1,s+2,s,s+2,s+3});
            }
        }
        mesh.Clear(); mesh.SetVertices(vertices); mesh.SetUVs(0,uv); mesh.subMeshCount=4;
        for(int i=0;i<4;i++) mesh.SetTriangles(indices[i],i);
        mesh.RecalculateNormals(); mesh.RecalculateBounds();
    }
    private void OnDestroy(){if(mesh) Destroy(mesh); if(fallback) Destroy(fallback); if(outlineFallback) Destroy(outlineFallback);}
}
