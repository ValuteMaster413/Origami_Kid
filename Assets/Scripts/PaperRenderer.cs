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
    private Material outlineFallback;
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
        GetComponent<MeshRenderer>().sharedMaterials = new[] {frontMaterial ? frontMaterial : fallback, backMaterial ? backMaterial : fallback, edgeMaterial ? edgeMaterial : fallback, outlineMaterial ? outlineMaterial : outlineFallback};
        Render(new PaperModel(paperSize));
    }
    public void Render(PaperModel model)
    {
        var vertices = new List<Vector3>(); var uv = new List<Vector2>();
        var indices = new[] {new List<int>(),new List<int>(),new List<int>(),new List<int>()};
        int Add(Vector3 p, Vector2 t) { int i=vertices.Count; vertices.Add(p); uv.Add(t); return i; }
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
            for(int i=0;i<v.Count;i++)
            {
                var a=v[i]; var b=v[(i+1)%v.Count];
                // Thin inward ribbons on both sides of each polygon, depth tested.
                if(outlineWidth>0)
                {
                    var inward=Vector3.Cross(f.Normal,(b.Position-a.Position).normalized)*outlineWidth;
                    for(int side=0;side<2;side++)
                    {
                        var lift=f.Normal*(thickness*.5f+.000015f)*(side==0?1:-1);
                        var x=a.Position+f.VisualOffset+lift; var y=b.Position+f.VisualOffset+lift;
                        int r=vertices.Count; Add(x,a.UV); Add(y,b.UV); Add(y+inward,b.UV); Add(x+inward,a.UV);
                        if(side==0) indices[3].AddRange(new[]{r,r+1,r+2,r,r+2,r+3});
                        else indices[3].AddRange(new[]{r,r+2,r+1,r,r+3,r+2});
                    }
                }
                // Only original sheet boundary, not internal creases.
                bool boundary=false;
                for(int k=0;k<2;k++) for(int e=0;e<2;e++)
                    boundary |= Mathf.Abs(a.UV[k]-e)<PaperModel.Epsilon && Mathf.Abs(b.UV[k]-e)<PaperModel.Epsilon;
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
