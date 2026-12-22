using System.Collections.Generic;
using UnityEngine;

// The artwork is authored in an upright 2D reference view, not on a specific
// sheet face. Fit that view to the player's result, then paint only the
// outermost real paper surface seen in that view (including VisualOffset).
internal static class PaperResultProjection
{
    private const int Grid=9;
    private static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;

    private struct Frame
    {
        internal Vector3 origin,u,v,normal;
        internal float uu,uv,vv,inv;
        internal Vector2 Project(Vector3 p)
        {
            Vector3 d=p-origin;
            float a=Vector3.Dot(d,u),b=Vector3.Dot(d,v);
            return new Vector2((a*vv-b*uv)*inv,(b*uu-a*uv)*inv);
        }
        internal Vector3 At(Vector2 p)=>origin+u*p.x+v*p.y;
        internal float Depth(Vector3 p)=>Vector3.Dot(p-origin,normal);
    }

    private static bool Fit(PaperModel model,Vector2[] reference,out Frame frame)
    {
        frame=default;
        var points=new List<Vector3>(Grid*Grid);
        var refs=new List<Vector2>(Grid*Grid);
        Vector3 pMean=Vector3.zero;Vector2 rMean=Vector2.zero;
        for(int x=0;x<Grid;x++)for(int y=0;y<Grid;y++)
        {
            var sampleUV=new Vector2((x+.371f)/Grid,(y+.619f)/Grid);
            if(!PaperInstructionCapture.PointAtUV(model,sampleUV,out var pos))continue;
            var r=reference[x*Grid+y];
            points.Add(pos);refs.Add(r);pMean+=pos;rMean+=r;
        }
        int count=points.Count;if(count<12)return false;
        pMean/=count;rMean/=count;
        float xx=0,xy=0,yy=0;Vector3 px=Vector3.zero,py=Vector3.zero;
        for(int i=0;i<count;i++)
        {
            Vector2 r=refs[i]-rMean;Vector3 p=points[i]-pMean;
            xx+=r.x*r.x;xy+=r.x*r.y;yy+=r.y*r.y;
            px+=r.x*p;py+=r.y*p;
        }
        float det=xx*yy-xy*xy;if(det<=1e-10f)return false;
        Vector3 u=(px*yy-py*xy)/det,v=(py*xx-px*xy)/det;
        float uu=Vector3.Dot(u,u),uv=Vector3.Dot(u,v),vv=Vector3.Dot(v,v);
        float denom=uu*vv-uv*uv;if(denom<=1e-12f)return false;
        frame=new Frame{origin=pMean-u*rMean.x-v*rMean.y,u=u,v=v,
            normal=Vector3.Cross(u,v).normalized,uu=uu,uv=uv,vv=vv,inv=1f/denom};
        return frame.normal.sqrMagnitude>.5f;
    }

    private sealed class Surface
    {
        internal PaperModel.Face face;
        // 0 = front material slot, 1 = back. Independent of stack order.
        internal int side;
        internal Vector2 uv0,xy0,u,v,lo,hi,uvLo,uvHi;
        internal float inv,depth0,depthU,depthV;
        internal Vector2 ToUV(Vector2 p)
        {
            var d=p-xy0;
            return uv0+new Vector2(Cross(d,v)*inv,Cross(u,d)*inv);
        }
        internal Vector2 ToXY(Vector2 uv)
        {var d=uv-uv0;return xy0+u*d.x+v*d.y;}
        internal float Depth(Vector2 uv)
        {var d=uv-uv0;return depth0+depthU*d.x+depthV*d.y;}
        internal bool Covers(Vector2 p,out Vector2 uv)
        {
            uv=default;
            if(p.x<lo.x-1e-5f||p.x>hi.x+1e-5f||p.y<lo.y-1e-5f||p.y>hi.y+1e-5f)return false;
            uv=ToUV(p);
            if(uv.x<uvLo.x-1e-6f||uv.x>uvHi.x+1e-6f||
                uv.y<uvLo.y-1e-6f||uv.y>uvHi.y+1e-6f)return false;
            return PaperCreases.Inside(face,uv);
        }
    }

    private static List<Surface> Build(PaperModel model,Frame frame,int direction,float halfThickness)
    {
        var result=new List<Surface>();
        foreach(var f in model.Faces)
        {
            float dot=Vector3.Dot(f.Normal,frame.normal)*direction;
            if(Mathf.Abs(dot)<1e-4f||!PaperCreases.TryMap(f,out var map))continue;
            int side=dot>0?0:1;
            // Precisely the same visual surface as PaperRenderer.Render.
            Vector3 lift=f.VisualOffset+f.Normal*(side==0?halfThickness:-halfThickness);
            Vector3 origin=map.P+lift;
            Vector2 xy=frame.Project(origin);
            Vector2 u=frame.Project(origin+map.U)-xy,v=frame.Project(origin+map.V)-xy;
            float det=Cross(u,v);if(Mathf.Abs(det)<1e-8f)continue;
            var face=new Surface{face=f,side=side,xy0=xy,uv0=map.UV,u=u,v=v,inv=1f/det,
                depth0=frame.Depth(origin)*direction,
                depthU=Vector3.Dot(map.U,frame.normal)*direction,
                depthV=Vector3.Dot(map.V,frame.normal)*direction};
            var p0=f.Vertices[0];
            face.lo=face.hi=frame.Project(p0.Position+lift);face.uvLo=face.uvHi=p0.UV;
            foreach(var p in f.Vertices)
            {
                var q=frame.Project(p.Position+lift);
                face.lo=Vector2.Min(face.lo,q);face.hi=Vector2.Max(face.hi,q);
                face.uvLo=Vector2.Min(face.uvLo,p.UV);face.uvHi=Vector2.Max(face.uvHi,p.UV);
            }
            result.Add(face);
        }
        return result;
    }

    private static Surface Outermost(List<Surface> surfaces,Vector2 p)
    {
        Surface best=null;float depth=float.NegativeInfinity;
        foreach(var f in surfaces)
        {
            if(!f.Covers(p,out var uv))continue;
            float d=f.Depth(uv);
            if(d>depth){depth=d;best=f;}
        }
        return best;
    }

    private static int PenguinColourScore(List<Surface> surfaces,bool colouredSideUp)
    {
        // The intended front has a coloured head and white chest. The
        // physical outer material can change when overlap order changes.
        Vector2[] points={new Vector2(-.38f,1.18f),new Vector2(.38f,1.18f),
            new Vector2(-.28f,.15f),new Vector2(.28f,.15f)};
        int score=0;
        for(int i=0;i<points.Length;i++)
        {
            var s=Outermost(surfaces,points[i]);if(s==null)continue;
            bool colored=(s.side==0)==colouredSideUp;
            if(colored==(i<2))score++;
        }
        return score;
    }

    private static int FoxMuzzleScore(List<Surface> surfaces)
    {
        // The fox's face should span the two tiny flaps of the middle
        // pocket, rather than a single large polygon on the reverse side.
        var left=Outermost(surfaces,new Vector2(-1.60f,.743f));
        var right=Outermost(surfaces,new Vector2(-1.345f,.743f));
        var noseLeft=Outermost(surfaces,new Vector2(-1.495f,.607f));
        var noseRight=Outermost(surfaces,new Vector2(-1.451f,.607f));
        int score=0;
        if(left!=null&&right!=null&&left!=right)score+=2;
        if(noseLeft!=null&&noseRight!=null&&noseLeft!=noseRight)score+=2;
        if(left!=null&&right!=null&&left!=right&&left==noseLeft&&right==noseRight)score++;
        return score;
    }

    private struct Stamp
    {
        internal int kind; // circle, curved eye, triangle
        internal Vector2 center,lo,hi;
        internal float scale,cos,sin;
        internal static Stamp Create(int kind,PaperResultMark m)
        {
            float degrees=m.angle*Mathf.Deg2Rad;
            float radius=(kind==0?.083f:kind==1?.09f:.085f)*m.scale;
            var h=Vector2.one*radius;
            return new Stamp{kind=kind,center=m.center,scale=m.scale,
                cos=Mathf.Cos(degrees),sin=Mathf.Sin(degrees),lo=m.center-h,hi=m.center+h};
        }
        internal bool Contains(Vector2 p)
        {
            // Inverse rotation and scale: the clicked centre stays fixed.
            var w=(p-center)/scale;
            var d=new Vector2(cos*w.x+sin*w.y,-sin*w.x+cos*w.y);
            if(kind==0)return d.sqrMagnitude<=.083f*.083f;
            if(kind==1)
            {
                const float r=.054f,half=.0075f;
                d.y+=.027f;
                if(d.y>=0&&Mathf.Abs(d.magnitude-r)<=half)return true;
                return (d-Vector2.right*r).sqrMagnitude<=half*half||
                    (d+Vector2.right*r).sqrMagnitude<=half*half;
            }
            // Centroid of the triangle is its movable/rotatable centre.
            var a=new Vector2(-.062f,.0236667f);
            var b=new Vector2(.062f,.0236667f);
            var c=new Vector2(0,-.0473333f);
            float s=Cross(b-a,d-a),t=Cross(c-b,d-b),q=Cross(a-c,d-c);
            return (s>=0&&t>=0&&q>=0)||(s<=0&&t<=0&&q<=0);
        }
    }

    private static Vector2[] Template(OrigamiFigure figure,PaperResultLayout layout)
    {
        if(layout!=null&&layout.referenceSamples!=null&&layout.referenceSamples.Length==Grid*Grid)
            return layout.referenceSamples;
        return figure==OrigamiFigure.Penguin?PenguinTemplate:FoxTemplate;
    }

    private static Camera ViewCamera(PaperRenderer target)
    {
        var ctl=target.GetComponent<PaperController>();
        Camera cam=ctl?ctl.InstructionCamera:null;
        return cam?cam:Camera.main;
    }
    private static int VisibleDirection(PaperRenderer target,Frame frame)
    {
        Camera cam=ViewCamera(target);
        Vector3 view=cam?target.transform.InverseTransformPoint(cam.transform.position)-frame.origin:frame.normal;
        if(cam&&cam.orthographic)view=target.transform.InverseTransformDirection(-cam.transform.forward);
        return Vector3.Dot(view,frame.normal)>=0?1:-1;
    }

#if UNITY_EDITOR
    internal static bool SetVisibleSide(PaperRenderer target,PaperModel model,OrigamiFigure figure,PaperResultLayout layout)
    {
        if(!Fit(model,Template(figure,layout),out var frame))return false;
        layout.direction=VisibleDirection(target,frame);return true;
    }

    internal static bool CaptureReference(PaperModel model,OrigamiFigure figure,PaperResultLayout layout)
    {
        // Recalibrate against the author's actual completed figure, not
        // necessarily the older reference geometry shipped with the patch.
        if(!Fit(model,Template(figure,layout),out var frame))return false;
        var samples=new Vector2[Grid*Grid];
        for(int x=0;x<Grid;x++)for(int y=0;y<Grid;y++)
        {
            var sampleUV=new Vector2((x+.371f)/Grid,(y+.619f)/Grid);
            if(!PaperInstructionCapture.PointAtUV(model,sampleUV,out var pos))return false;
            samples[x*Grid+y]=frame.Project(pos);
        }
        layout.referenceSamples=samples;return true;
    }

    internal static bool Locate(PaperRenderer target,PaperModel model,OrigamiFigure figure,
        PaperResultLayout layout,Vector2 screen,out Vector2 center,out string error)
    {
        center=default;error="";
        if(!Fit(model,Template(figure,layout),out var frame)){error="Could not fit the result.";return false;}
        if(layout.direction!=0&&VisibleDirection(target,frame)!=layout.direction)
        {error="Turn to the selected front or press Use visible side.";return false;}
        Camera cam=ViewCamera(target);if(!cam){error="No camera.";return false;}
        var ray=cam.ScreenPointToRay(screen);
        var origin=target.transform.InverseTransformPoint(ray.origin);
        var dir=target.transform.InverseTransformVector(ray.direction).normalized;
        float half=target.LayerSpacing/2.16f,best=float.PositiveInfinity;
        Vector3 hit=default;
        foreach(var f in model.Faces)
        {
            if(f.Vertices.Count<3)continue;
            var n=f.Normal;float den=Vector3.Dot(n,dir);
            if(Mathf.Abs(den)<1e-6f)continue;
            Vector3 offset=f.VisualOffset+n*(den<0?half:-half);
            float t=Vector3.Dot(n,f.Vertices[0].Position+offset-origin)/den;
            if(t<=0||t>=best)continue;
            Vector3 p=origin+dir*t;
            bool inside=true;
            for(int i=0;i<f.Vertices.Count;i++)
            {
                var a=f.Vertices[i].Position+offset;
                var b=f.Vertices[(i+1)%f.Vertices.Count].Position+offset;
                var edge=b-a;if(edge.sqrMagnitude<1e-14f)continue;
                if(Vector3.Dot(Vector3.Cross(edge.normalized,p-a),n)<-PaperModel.Epsilon*2)
                {inside=false;break;}
            }
            if(inside){best=t;hit=p;}
        }
        if(float.IsPositiveInfinity(best)){error="Click on the paper itself.";return false;}
        center=frame.Project(hit);return true;
    }
#endif

    private static bool Overlap(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
    {return !(b.x<c.x||a.x>d.x||b.y<c.y||a.y>d.y);}

    // Rasterize directly in UV, not onto a screen image: every individual
    // texel is assigned to the actual visible sheet face. Thus an eye can
    // span subdivisions and a nose can span two folded flaps. A hidden or
    // coincident lower layer never receives a stray part of the drawing.
    private static int Paint(List<Surface> surfaces,Stamp stamp,byte[][] masks,int n)
    {
        int painted=0;
        foreach(var s in surfaces)
        {
            if(!Overlap(s.lo,s.hi,stamp.lo,stamp.hi))continue;
            Vector2 a=s.ToUV(stamp.lo),b=s.ToUV(stamp.hi);
            Vector2 c=s.ToUV(new Vector2(stamp.lo.x,stamp.hi.y));
            Vector2 d=s.ToUV(new Vector2(stamp.hi.x,stamp.lo.y));
            var lo=Vector2.Max(s.uvLo,Vector2.Min(Vector2.Min(a,b),Vector2.Min(c,d)));
            var hi=Vector2.Min(s.uvHi,Vector2.Max(Vector2.Max(a,b),Vector2.Max(c,d)));
            if(lo.x>hi.x||lo.y>hi.y)continue;
            int x0=Mathf.Clamp(Mathf.FloorToInt(lo.x*n),0,n-1),x1=Mathf.Clamp(Mathf.CeilToInt(hi.x*n),0,n-1);
            int y0=Mathf.Clamp(Mathf.FloorToInt(lo.y*n),0,n-1),y1=Mathf.Clamp(Mathf.CeilToInt(hi.y*n),0,n-1);
            var mask=masks[s.side];
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
            {
                int index=y*n+x,m=mask[index];if(m==15)continue;
                for(int bit=0;bit<4;bit++)
                {
                    if((m&(1<<bit))!=0)continue;
                    var uv=new Vector2((x+((bit&1)==0?.25f:.75f))/n,(y+((bit&2)==0?.25f:.75f))/n);
                    var p=s.ToXY(uv);
                    if(!stamp.Contains(p)||!PaperCreases.Inside(s.face,uv))continue;
                    if(Outermost(surfaces,p)!=s)continue;
                    m|=1<<bit;
                }
                if(mask[index]!=m)painted++;
                mask[index]=(byte)m;
            }
        }
        return painted;
    }

    internal static bool TryPaint(PaperRenderer target,PaperModel model,OrigamiFigure figure,int n,
        out byte[][] masks,out string detail,PaperResultLayout customLayout=null)
    {
        masks=null;detail="";
        if(figure!=OrigamiFigure.Penguin&&figure!=OrigamiFigure.Fox)return false;
        var layout=customLayout??PaperResultLayouts.Get(figure);
        if(!layout.Valid(figure))layout=PaperResultLayout.Default(figure);
        var stamps=new Stamp[layout.marks.Length];
        for(int i=0;i<stamps.Length;i++)
            stamps[i]=Stamp.Create(figure==OrigamiFigure.Penguin?0:(i==2?2:1),layout.marks[i]);
        if(!Fit(model,Template(figure,layout),out var frame)){detail="Reference view fit failed";return false;}
        int direction=layout.direction!=0?layout.direction:VisibleDirection(target,frame);
        float halfThickness=target.LayerSpacing/2.16f;
        var surfaces=Build(model,frame,direction,halfThickness);
        if(layout.direction==0&&figure==OrigamiFigure.Penguin)
        {
            var opposite=Build(model,frame,-direction,halfThickness);
            if(PenguinColourScore(opposite,target.ColoredSideUp)>PenguinColourScore(surfaces,target.ColoredSideUp))
            {surfaces=opposite;direction=-direction;}
        }
        else if(layout.direction==0)
        {
            var opposite=Build(model,frame,-direction,halfThickness);
            // Keep the side the player is looking at unless it is plainly
            // the unsplit back and the other side has the two muzzle flaps.
            if(FoxMuzzleScore(surfaces)<=1&&FoxMuzzleScore(opposite)>=4)
            {surfaces=opposite;direction=-direction;}
        }
        masks=new[]{new byte[n*n],new byte[n*n]};
        var counts=new int[stamps.Length];
        for(int i=0;i<stamps.Length;i++)counts[i]=Paint(surfaces,stamps[i],masks,n);
        int front=0,back=0;
        foreach(byte b in masks[0])if(b!=0)front++;
        foreach(byte b in masks[1])if(b!=0)back++;
        detail=$"view={direction}, visible ink texels front={front}, back={back}, per-mark={string.Join(",",counts)}";
        if(front+back==0){masks=null;return false;}
        if(front==0)masks[0]=null;
        if(back==0)masks[1]=null;
        return true;
    }

    // UV-grid samples of the original recorded final poses, in the upright
    // artwork coordinates. Only sample positions are used, not face IDs or
    // the recorded VisualOffset, so the actual player's stack is authoritative.
    private static readonly Vector2[] PenguinTemplate = {
        new Vector2(0.0584542f, 0.5903607f),
        new Vector2(0.2941564f, 0.7140799f),
        new Vector2(0.5298587f, 0.4783776f),
        new Vector2(0.7655609f, 0.2426753f),
        new Vector2(1.0012632f, 0.0069730f),
        new Vector2(0.8843549f, -0.2287293f),
        new Vector2(1.0712459f, -0.4644316f),
        new Vector2(1.3069484f, -0.2380593f),
        new Vector2(1.5426507f, -0.0023570f),
        new Vector2(-0.1772481f, 0.7140799f),
        new Vector2(0.0584542f, 0.4783776f),
        new Vector2(0.2941564f, 0.2426753f),
        new Vector2(0.5298587f, 0.0069730f),
        new Vector2(0.7655609f, -0.2287293f),
        new Vector2(1.0012632f, -0.4644316f),
        new Vector2(0.8843548f, -0.2380593f),
        new Vector2(1.0712460f, -0.0023570f),
        new Vector2(1.3069484f, 0.2333453f),
        new Vector2(-0.4129504f, 0.4783775f),
        new Vector2(-0.1772481f, 0.2426752f),
        new Vector2(0.0584542f, 0.0069730f),
        new Vector2(0.2941564f, -0.2287293f),
        new Vector2(0.5298587f, -0.4644316f),
        new Vector2(0.7655610f, -0.2380593f),
        new Vector2(1.0012632f, -0.0023570f),
        new Vector2(0.8843548f, 0.2333453f),
        new Vector2(1.0712460f, 0.4690476f),
        new Vector2(-0.6486526f, 0.2426752f),
        new Vector2(-0.4129503f, 0.0069729f),
        new Vector2(-0.1772481f, -0.2287294f),
        new Vector2(0.0584542f, -0.4644316f),
        new Vector2(0.2941564f, -0.2380593f),
        new Vector2(0.5298587f, -0.0023570f),
        new Vector2(0.7655609f, 0.2333453f),
        new Vector2(1.0012632f, 0.4690475f),
        new Vector2(0.8843548f, 0.7047498f),
        new Vector2(-0.8843548f, 0.0069729f),
        new Vector2(-0.6486526f, -0.2287294f),
        new Vector2(-0.4129503f, -0.4644317f),
        new Vector2(-0.1772481f, -0.2380593f),
        new Vector2(0.0584541f, -0.0023570f),
        new Vector2(0.2941564f, 0.2333453f),
        new Vector2(0.5298587f, 0.4690476f),
        new Vector2(0.7655609f, 0.7047498f),
        new Vector2(1.0012632f, 0.9404521f),
        new Vector2(-1.0012632f, -0.2287294f),
        new Vector2(-0.8843548f, -0.4644317f),
        new Vector2(-0.6486526f, -0.2380593f),
        new Vector2(-0.4129504f, -0.0023570f),
        new Vector2(-0.1772482f, 0.2333453f),
        new Vector2(0.0584541f, 0.4690476f),
        new Vector2(0.2941564f, 0.7047498f),
        new Vector2(0.5298587f, 0.9404521f),
        new Vector2(0.7655609f, 1.1761543f),
        new Vector2(-0.9361318f, -0.4644317f),
        new Vector2(-1.0012632f, -0.2380593f),
        new Vector2(-0.8843549f, -0.0023570f),
        new Vector2(-0.6486527f, 0.2333453f),
        new Vector2(-0.4129504f, 0.4690475f),
        new Vector2(-0.1772481f, 0.7047498f),
        new Vector2(0.0584541f, 0.9404521f),
        new Vector2(0.2941564f, 1.1761544f),
        new Vector2(0.5298587f, 1.4118566f),
        new Vector2(-1.1718342f, -0.2380593f),
        new Vector2(-0.9361319f, -0.0023570f),
        new Vector2(-1.0012631f, 0.2333453f),
        new Vector2(-0.8843549f, 0.4690475f),
        new Vector2(-0.6486526f, 0.7047498f),
        new Vector2(-0.4129504f, 0.9404520f),
        new Vector2(-0.1772481f, 1.1761543f),
        new Vector2(0.0584541f, 1.4118566f),
        new Vector2(0.2941564f, 1.6475589f),
        new Vector2(-1.4075366f, -0.0023570f),
        new Vector2(-1.1718342f, 0.2333453f),
        new Vector2(-0.9361319f, 0.4690475f),
        new Vector2(-1.0012632f, 0.7047498f),
        new Vector2(-0.8843549f, 0.9404520f),
        new Vector2(-0.6486526f, 1.1761543f),
        new Vector2(-0.4129503f, 1.4118565f),
        new Vector2(-0.1772481f, 1.6475588f),
        new Vector2(0.0584541f, 1.6959558f),
    };
    private static readonly Vector2[] FoxTemplate = {
        new Vector2(-1.3049046f, 0.9376524f),
        new Vector2(-1.3809434f, 0.6131077f),
        new Vector2(-1.4569821f, 0.2885630f),
        new Vector2(-1.4068631f, -0.0356409f),
        new Vector2(-1.3475864f, -0.2826275f),
        new Vector2(-1.4253775f, 0.0415017f),
        new Vector2(-1.4390627f, 0.3658040f),
        new Vector2(-1.3634506f, 0.6903475f),
        new Vector2(-1.4704416f, 0.6970784f),
        new Vector2(-1.4425729f, 0.7124525f),
        new Vector2(-1.2383156f, 0.6904084f),
        new Vector2(-1.1605247f, 0.3662792f),
        new Vector2(-1.0827339f, 0.0421500f),
        new Vector2(-1.0234572f, -0.2048365f),
        new Vector2(-1.1012483f, 0.1192926f),
        new Vector2(-1.1790393f, 0.4434217f),
        new Vector2(-1.2568304f, 0.7675509f),
        new Vector2(-1.5781494f, 0.6937814f),
        new Vector2(-1.4235619f, 0.3881646f),
        new Vector2(-1.0994328f, 0.4659554f),
        new Vector2(-0.8733608f, 0.4285739f),
        new Vector2(-0.7586047f, 0.1199409f),
        new Vector2(-0.6993281f, -0.1270456f),
        new Vector2(-0.7771191f, 0.1970835f),
        new Vector2(-0.9153913f, 0.4958583f),
        new Vector2(-1.1765755f, 0.4474420f),
        new Vector2(-1.5006083f, 0.3696515f),
        new Vector2(-1.3457710f, 0.0640355f),
        new Vector2(-1.0216419f, 0.1418263f),
        new Vector2(-0.8106687f, 0.1721812f),
        new Vector2(-0.9794676f, -0.0307338f),
        new Vector2(-0.8448980f, -0.2461567f),
        new Vector2(-1.0214984f, 0.0365506f),
        new Vector2(-0.7746555f, 0.2011035f),
        new Vector2(-1.0987848f, 0.1233128f),
        new Vector2(-1.4229140f, 0.0455221f),
        new Vector2(-1.2679802f, -0.2600937f),
        new Vector2(-0.9438510f, -0.1823028f),
        new Vector2(-0.6340683f, -0.1105260f),
        new Vector2(-0.9167756f, -0.2871266f),
        new Vector2(-1.1276054f, -0.4227572f),
        new Vector2(-0.8494913f, -0.2450955f),
        new Vector2(-0.6968648f, -0.1230257f),
        new Vector2(-1.0209940f, -0.2008164f),
        new Vector2(-1.3451232f, -0.2786071f),
        new Vector2(-1.3257010f, -0.0195904f),
        new Vector2(-1.0015719f, 0.0582006f),
        new Vector2(-0.7651056f, 0.0992425f),
        new Vector2(-1.0478129f, -0.0773578f),
        new Vector2(-0.9178368f, -0.2917195f),
        new Vector2(-0.9805290f, -0.0353268f),
        new Vector2(-0.7545854f, 0.1174781f),
        new Vector2(-1.0787146f, 0.0396874f),
        new Vector2(-1.4028438f, -0.0381033f),
        new Vector2(-1.4034920f, 0.3045387f),
        new Vector2(-1.0793629f, 0.3823297f),
        new Vector2(-0.9417060f, 0.3819498f),
        new Vector2(-0.7696992f, 0.1003039f),
        new Vector2(-0.6351296f, -0.1151188f),
        new Vector2(-0.8117302f, 0.1675882f),
        new Vector2(-0.8744225f, 0.4239810f),
        new Vector2(-1.1565052f, 0.3638166f),
        new Vector2(-1.4806344f, 0.2860259f),
        new Vector2(-1.4622435f, 0.6287194f),
        new Vector2(-1.1571539f, 0.7064589f),
        new Vector2(-1.0768991f, 0.3863499f),
        new Vector2(-0.9991084f, 0.0622207f),
        new Vector2(-0.9398319f, -0.1847655f),
        new Vector2(-1.0176225f, 0.1393636f),
        new Vector2(-1.0954132f, 0.4634927f),
        new Vector2(-1.2342959f, 0.6879457f),
        new Vector2(-1.5584251f, 0.6101551f),
        new Vector2(-1.4702712f, 0.8076914f),
        new Vector2(-1.4787959f, 0.6326883f),
        new Vector2(-1.4010283f, 0.3085591f),
        new Vector2(-1.3232376f, -0.0155700f),
        new Vector2(-1.2639611f, -0.2625562f),
        new Vector2(-1.3417517f, 0.0615730f),
        new Vector2(-1.4195424f, 0.3857021f),
        new Vector2(-1.4973331f, 0.7098312f),
        new Vector2(-1.6362157f, 0.9342842f),
    };
}
