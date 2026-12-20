using System.Collections.Generic;
using UnityEngine;

// Geometry assist: change the requested line BEFORE splitting paper.
// No welding, UV rounding, or moving an already-created material vertex.
internal sealed class PaperSnapSolver
{
    internal struct Result
    {
        internal Vector3 Origin,Axis,Side,Target,A,B;
        internal bool Snapped,TargetLocked;
        internal string Label;
    }
    struct Anchor
    {
        internal Vector3 P;
        internal int Kind; // 0: exact vertex, 1: material grid, 2: midpoint
    }
    struct Line
    {
        internal Vector3 A,B;
    }
    readonly List<Anchor> anchors=new List<Anchor>();
    readonly List<Line> lines=new List<Line>();
    readonly List<Vector3> directions=new List<Vector3>();
    readonly List<PaperModel.Face> planar=new List<PaperModel.Face>();
    readonly Vector3 normal,planePoint;
    readonly float size,tolerance;
    readonly float angleCos=Mathf.Cos(5f*Mathf.Deg2Rad);
    Result previous;
    bool sticky;

    internal PaperSnapSolver(PaperTopology topology,int seed,Transform paper,Camera camera,
        float paperSize,float snapPixels,Vector3 grab)
    {
        size=paperSize;var reference=topology.Model.Faces[seed];
        normal=reference.Normal;planePoint=reference.Vertices[0].Position;
        Vector3 u=Vector3.ProjectOnPlane(paper.InverseTransformDirection(camera.transform.right),normal).normalized;
        if(u.sqrMagnitude<.99f)u=Vector3.ProjectOnPlane(paper.InverseTransformDirection(camera.transform.up),normal).normalized;
        var v=Vector3.Cross(normal,u).normalized;
        float step=Mathf.Max(.01f,size*.05f);
        var screen=camera.WorldToScreenPoint(paper.TransformPoint(grab));
        float sx=((Vector2)(camera.WorldToScreenPoint(paper.TransformPoint(grab+u*step))-screen)).magnitude/step;
        float sy=((Vector2)(camera.WorldToScreenPoint(paper.TransformPoint(grab+v*step))-screen)).magnitude/step;
        tolerance=Mathf.Clamp(snapPixels/Mathf.Max(1f,Mathf.Max(sx,sy)),size*.0025f,size*.035f);

        // A rigid face maps the original material axes to exact 3D axes.
        // Include their 45-degree directions; don't quantize arbitrary folds.
        if(PaperCreases.TryMap(reference,out var basis))
        {
            AddDirection(basis.U);AddDirection(basis.V);
            AddDirection(basis.U.normalized+basis.V.normalized);
            AddDirection(basis.U.normalized-basis.V.normalized);
        }
        foreach(var f in topology.Model.Faces)
        {
            if(!Coplanar(f))continue;
            planar.Add(f);
            foreach(var p in f.Vertices)AddAnchor(p.Position,0);
            if(PaperCreases.TryMap(f,out var map))
            {
                // Corners, edge midpoints and centre of the original sheet
                // remain exact after any number of rigid folds.
                for(int x=0;x<3;x++)for(int y=0;y<3;y++)
                {
                    var q=new Vector2(x*.5f,y*.5f);
                    if(PaperCreases.Inside(f,q))AddAnchor(map.Map(q),1);
                }
            }
        }
        foreach(var e in topology.Edges)
        {
            if(!OnPlane(e.A)||!OnPlane(e.B))continue;
            AddAnchor(e.A,0);AddAnchor(e.B,0);
            AddAnchor((e.A+e.B)*.5f,2);
            AddDirection(e.B-e.A);AddDirection(Vector3.Cross(normal,e.B-e.A));
            if(e.Crease&&(e.B-e.A).sqrMagnitude>size*size*.0001f)
                lines.Add(new Line{A=e.A,B=e.B});
        }
        // The intersected sheet may have an exact central junction even
        // where one polygon lost the collinear T-junction vertex.
        foreach(var s in topology.Seams)
        {
            if(OnPlane(s.P))AddAnchor(s.P,0);
            if(OnPlane(s.Q))AddAnchor(s.Q,0);
        }
    }
    bool OnPlane(Vector3 p)=>Mathf.Abs(Vector3.Dot(p-planePoint,normal))<=PaperModel.Epsilon*4f;
    bool Coplanar(PaperModel.Face f)
    {
        if(Mathf.Abs(Vector3.Dot(f.Normal,normal))<.99999f)return false;
        foreach(var v in f.Vertices)if(!OnPlane(v.Position))return false;
        return true;
    }
    Vector3 Project(Vector3 p)=>p-normal*Vector3.Dot(p-planePoint,normal);
    void AddAnchor(Vector3 p,int kind)
    {
        p=Project(p);
        for(int i=0;i<anchors.Count;i++)
            if((anchors[i].P-p).sqrMagnitude<1e-10f)
            {if(kind<anchors[i].Kind)anchors[i]=new Anchor{P=p,Kind=kind};return;}
        anchors.Add(new Anchor{P=p,Kind=kind});
    }
    void AddDirection(Vector3 d)
    {
        d=Vector3.ProjectOnPlane(d,normal).normalized;
        if(d.sqrMagnitude<.99f)return;
        foreach(var a in directions)if(Mathf.Abs(Vector3.Dot(a,d))>.999999f)return;
        directions.Add(d);
    }
    float Distance(Vector3 p,Vector3 origin,Vector3 axis)
        => Vector3.Cross(p-origin,axis).magnitude;
    internal Vector3 SnapGrab(PaperPicker.Hit hit)
    {
        if(hit.Type!=PaperPicker.Kind.Edge)return hit.Point;
        // An edge midpoint is a valid grab landmark too. Don't drag from
        // an arbitrary subtly off-centre material coordinate.
        float best=tolerance*tolerance;Vector3 answer=hit.Point;
        foreach(var a in anchors)
        {
            if(PaperTopology.SegmentDistanceSq(a.P,hit.A,hit.B)>PaperTopology.Join*PaperTopology.Join)continue;
            float d=(a.P-hit.Point).sqrMagnitude;
            if(d<best){best=d;answer=a.P;}
        }
        return answer;
    }

    internal Result Solve(Vector3 grab,Vector3 requested,Vector3 up,bool enabled)
    {
        requested=Project(requested);grab=Project(grab);
        Vector3 raw=requested-grab;
        var axis=Vector3.Cross(-raw.normalized,up).normalized;
        var origin=(grab+requested)*.5f;
        if(raw.sqrMagnitude<1e-10f)return default;
        if(!enabled){sticky=false;return Make(grab,origin,axis,up,false,"");}
        bool keep=sticky&&(requested-previous.Target).magnitude<tolerance*1.35f&&
            (previous.Target-grab).magnitude>tolerance*.4f;
        if(keep&&previous.TargetLocked)return previous;
        sticky=false;

        Line line;
        // An actual destination is evaluated BEFORE an approximate existing
        // crease. Otherwise the approach direction can steal the corner snap.
        // Match the intended point to a real vertex/centre. A perpendicular
        // bisector of these exact endpoints makes their 180-degree images equal.
        float best=tolerance*tolerance;Vector3 target=requested;int kind=-1;
        foreach(var a in anchors)
        {
            if((a.P-grab).magnitude<Mathf.Max(size*.002f,raw.magnitude*.45f))continue;
            float d=(a.P-requested).sqrMagnitude*(a.Kind==2?1.12f:1f);
            if(d<best){best=d;target=a.P;kind=a.Kind;}
        }
        if(kind>=0)
        {
            axis=Vector3.Cross((grab-target).normalized,up).normalized;
            origin=(grab+target)*.5f;
            if(Existing(grab,origin,axis,out line))
            {
                var old=Make(grab,line.A,(line.B-line.A).normalized,up,true,"Existing crease");
                // Reuse only if the existing hinge maps this exact source
                // to the intended destination, not merely a nearby line.
                if((old.Target-target).magnitude<=size*.0002f)
                {old.TargetLocked=true;return Remember(old,true);}
            }
            var exact=Make(grab,origin,axis,up,true,kind==0?"Corner":"Landmark");
            exact.TargetLocked=true;
            return Remember(exact,true);
        }
        if(keep)return previous;
        // Approximate free-line dragging still favours an existing crease.
        if(Existing(grab,origin,axis,out line))
            return Remember(Make(grab,line.A,(line.B-line.A).normalized,up,true,"Existing crease"),true);

        // Two existing junctions near the requested cut pin its exact line.
        // With only one junction, offset the chosen line through that point.
        var nearby=new List<Anchor>();
        foreach(var a in anchors)
            if(Distance(a.P,origin,axis)<tolerance*.8f&&
                (a.P-grab).magnitude>Mathf.Max(size*.004f,raw.magnitude*.18f))
                nearby.Add(a);
        float pairScore=float.PositiveInfinity;Vector3 pa=default,pb=default;bool pair=false;
        for(int i=0;i<nearby.Count;i++)for(int j=i+1;j<nearby.Count;j++)
        {
            var a=nearby[i];var b=nearby[j];var d=b.P-a.P;
            float len=d.magnitude;
            if(len<Mathf.Max(size*.12f,tolerance*2))continue;
            d/=len;
            if(Mathf.Abs(Vector3.Dot(d,axis))<angleCos||Distance(grab,a.P,d)<raw.magnitude*.16f)continue;
            float score=(Distance(a.P,origin,axis)+Distance(b.P,origin,axis))/tolerance+
                (1-Mathf.Abs(Vector3.Dot(d,axis)))*80f+(a.Kind+b.Kind)*.12f;
            if(score<pairScore){pairScore=score;pa=a.P;pb=b.P;pair=true;}
        }
        if(pair)
        {
            var direction=(pb-pa).normalized;
            if(Existing(grab,pa,direction,out line))
                return Remember(Make(grab,line.A,(line.B-line.A).normalized,up,true,"Existing crease"),true);
            return Remember(Make(grab,pa,direction,up,true,"Aligned junctions"),true);
        }

        bool snapped=false;
        float dot=angleCos;var originalAxis=axis;var chosenAxis=axis;
        foreach(var direction in directions)
        {
            float d=Mathf.Abs(Vector3.Dot(originalAxis,direction));
            if(d>dot){dot=d;chosenAxis=Vector3.Dot(originalAxis,direction)>=0?direction:-direction;snapped=true;}
        }
        axis=chosenAxis;
        // Re-evaluate the distance after direction snapping. Don't attach
        // a cut to the grabbed vertex itself (that would move no paper).
        float near=tolerance*.8f;Vector3 pin=default;bool pinFound=false;
        foreach(var a in nearby)
        {
            float d=Distance(a.P,origin,axis);
            if(d<near&&Distance(grab,a.P,axis)>raw.magnitude*.16f)
            {near=d;pin=a.P;pinFound=true;}
        }
        if(pinFound){origin=pin;snapped=true;}
        if(Existing(grab,origin,axis,out line))
            return Remember(Make(grab,line.A,(line.B-line.A).normalized,up,true,"Existing crease"),true);
        return Remember(Make(grab,origin,axis,up,snapped,pinFound?"Shared vertex":snapped?"Aligned angle":""),pinFound);
    }
    bool Existing(Vector3 grab,Vector3 origin,Vector3 axis,out Line found)
    {
        found=default;float best=float.PositiveInfinity;
        float grabDistance=Distance(grab,origin,axis);
        foreach(var l in lines)
        {
            var d=(l.B-l.A).normalized;
            float dot=Mathf.Abs(Vector3.Dot(d,axis));
            if(dot<angleCos)continue;
            float a=Distance(l.A,origin,axis),b=Distance(l.B,origin,axis);
            float c=Distance(origin,l.A,d);
            if(c>tolerance||Mathf.Max(a,b)>tolerance*1.35f||
                Distance(grab,l.A,d)<Mathf.Max(size*.002f,grabDistance*.35f))continue;
            float score=(a+b+c)/tolerance+(1-dot)*80f;
            if(score<best){best=score;found=l;}
        }
        return !float.IsInfinity(best);
    }
    Result Remember(Result result,bool stick){previous=result;sticky=stick&&result.Snapped;return result;}
    Result Make(Vector3 grab,Vector3 origin,Vector3 axis,Vector3 up,bool snapped,string label)
    {
        origin=Project(origin);axis=Vector3.ProjectOnPlane(axis,normal).normalized;
        Vector3 side=Vector3.ProjectOnPlane(grab-origin,axis).normalized;
        side=Vector3.ProjectOnPlane(side,normal).normalized;
        axis=Vector3.Cross(side,up).normalized;
        float distance=Vector3.Dot(grab-origin,side);
        var result=new Result{Origin=origin,Axis=axis,Side=side,Target=grab-2*distance*side,Snapped=snapped,Label=label};
        float lo=float.PositiveInfinity,hi=float.NegativeInfinity;
        foreach(var f in planar)
        {
            var v=f.Vertices;
            for(int i=0;i<v.Count;i++)
            {
                var a=v[i].Position;var b=v[(i+1)%v.Count].Position;
                float x=Vector3.Dot(a-origin,side),y=Vector3.Dot(b-origin,side);
                if(Mathf.Abs(x)<PaperModel.Epsilon)Extend(a,origin,axis,ref lo,ref hi);
                if(x*y<0&&Mathf.Abs(x-y)>PaperModel.Epsilon)
                    Extend(Vector3.Lerp(a,b,x/(x-y)),origin,axis,ref lo,ref hi);
            }
        }
        if(float.IsInfinity(lo)){lo=-size*.05f;hi=size*.05f;}
        result.A=origin+axis*lo;result.B=origin+axis*hi;return result;
    }
    static void Extend(Vector3 p,Vector3 origin,Vector3 axis,ref float lo,ref float hi)
    {float t=Vector3.Dot(p-origin,axis);lo=Mathf.Min(lo,t);hi=Mathf.Max(hi,t);}
}
