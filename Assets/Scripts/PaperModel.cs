using System;
using System.Collections.Generic;
using UnityEngine;

// All positions are in paper-object local space. UV stores undeformed material coordinates.
public sealed class PaperModel
{
    public const float Epsilon = 0.00001f;
    public readonly struct Vertex
    {
        public readonly Vector2 UV;
        public readonly Vector3 Position;
        public Vertex(Vector2 uv, Vector3 position) { UV = uv; Position = position; }
        public static Vertex Lerp(Vertex a, Vertex b, float t) => new Vertex(Vector2.Lerp(a.UV,b.UV,t), Vector3.Lerp(a.Position,b.Position,t));
    }
    public sealed class Face
    {
        private readonly List<Vertex> vertices;
        private readonly IReadOnlyList<Vertex> vertexView;
        private readonly Vector3 cachedNormal;
        public IReadOnlyList<Vertex> Vertices => vertexView;
        public readonly Vector3 VisualOffset;
        public Face(IEnumerable<Vertex> source, Vector3 visualOffset = default) { vertices = new List<Vertex>(source); VisualOffset = visualOffset; vertexView = vertices.AsReadOnly(); cachedNormal = ComputeNormal(); }
        public Face WithOffset(Vector3 offset) => new Face(vertices, offset);
        public Vector3 Normal => cachedNormal;
        private Vector3 ComputeNormal()
        {
                Vector3 sum = Vector3.zero;
                for (int i = 1; i < vertices.Count - 1; i++)
                    sum += Vector3.Cross(vertices[i].Position - vertices[0].Position,
                                         vertices[i + 1].Position - vertices[0].Position);
                float length = sum.magnitude;
                return length > 1e-12f ? sum / length : Vector3.zero;
        }
        public Face Rotate(Vector3 origin, Quaternion rotation)
        {
            var result = new List<Vertex>();
            foreach(var v in vertices) result.Add(new Vertex(v.UV, origin + rotation*(v.Position-origin)));
            return new Face(result, rotation * VisualOffset);
        }
        public float Area()
        {
            float area=0;
            for(int i=1;i<vertices.Count-1;i++) area += Vector3.Cross(vertices[i].Position-vertices[0].Position,vertices[i+1].Position-vertices[0].Position).magnitude*0.5f;
            return area;
        }
    }
    private readonly List<Face> faces;
    private readonly IReadOnlyList<Face> faceView;
    public float LayerSpacing { get; }
    public IReadOnlyList<Face> Faces => faceView;
    public PaperModel(float size, float layerSpacing = .0032f)
    {
        if(size <= Epsilon) throw new ArgumentOutOfRangeException(nameof(size));
        LayerSpacing=layerSpacing;
        float h=size/2;
        faces=new List<Face>{new Face(new[]{new Vertex(new Vector2(0,0),new Vector3(-h,0,-h)),new Vertex(new Vector2(0,1),new Vector3(-h,0,h)),new Vertex(new Vector2(1,1),new Vector3(h,0,h)),new Vertex(new Vector2(1,0),new Vector3(h,0,-h))})};
        faceView=faces.AsReadOnly();
    }
    public PaperModel(IEnumerable<Face> source, float layerSpacing = .0032f) { faces=new List<Face>(source); faceView=faces.AsReadOnly(); LayerSpacing=layerSpacing; }
    // Faces and vertices are immutable; sharing them between snapshots is safe.
    public PaperModel Snapshot() => new PaperModel(faces, LayerSpacing);
    public float Area() { float sum=0; foreach(var f in faces) sum+=f.Area(); return sum; }
    // Material-space adjacency supports partial shared edges (T junctions).
    public static bool Adjacent(Face a, Face b)
    {
        for(int i=0;i<a.Vertices.Count;i++) for(int j=0;j<b.Vertices.Count;j++)
        {
            Vector2 p=a.Vertices[i].UV, q=a.Vertices[(i+1)%a.Vertices.Count].UV;
            Vector2 r=b.Vertices[j].UV, s=b.Vertices[(j+1)%b.Vertices.Count].UV;
            Vector2 d=q-p; float len=d.magnitude; if(len<Epsilon) continue; d/=len;
            if(Mathf.Abs(d.x*(r-p).y-d.y*(r-p).x)>Epsilon || Mathf.Abs(d.x*(s-p).y-d.y*(s-p).x)>Epsilon) continue;
            float x=Vector2.Dot(r-p,d), y=Vector2.Dot(s-p,d);
            if(Mathf.Min(len,Mathf.Max(x,y))-Mathf.Max(0,Mathf.Min(x,y))>Epsilon) return true;
        }
        return false;
    }
}
