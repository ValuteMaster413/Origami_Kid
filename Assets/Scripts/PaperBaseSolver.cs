using System.Collections.Generic;
using UnityEngine;

// Symmetric preliminary-base motion of the ORIGINAL square. Eight material
// sectors retain their 45-degree angle throughout. A single parameter opens
// the whole flower to a square or collapses it to a square base.
internal static class PaperBaseSolver
{
    static readonly Vector2 Center=new Vector2(.5f,.5f);
    static readonly Vector2[] UV={
        new Vector2(1,1),new Vector2(.5f,1),new Vector2(0,1),new Vector2(0,.5f),
        new Vector2(0,0),new Vector2(.5f,0),new Vector2(1,0),new Vector2(1,.5f)};
    internal sealed class Plan
    {
        internal PaperModel Original,Split;
        internal Vector3 Pivot,X,Y,Z;
        internal int Offset,Branch;
        internal float A,B,StartAngle,MinAngle,MaxAngle;
        internal Quaternion[] Frames;
        internal PaperCornerFan.Fan ContactState;
        internal PaperCornerFan.Motion Groups;
        internal List<Vector4> Marks=new List<Vector4>();
    }
    static float Cross(Vector2 a,Vector2 b)=>a.x*b.y-a.y*b.x;
    static bool HasRadialCreases(PaperTopology t)
    {
        var dirs=new List<Vector2>();
        foreach(var s in t.Seams)
        {
            if(!s.Crease||PaperTopology.MaterialDistanceSq(Center,s.U,s.V)>1e-9f)continue;
            var d=(s.V-s.U).normalized;bool duplicate=false;
            foreach(var old in dirs)if(Mathf.Abs(Vector2.Dot(old,d))>.99999f){duplicate=true;break;}
            if(!duplicate)dirs.Add(d);
        }
        // Never introduce an assisted base into a pristine square or a
        // single unrelated fold. Two existing radial crease axes are needed.
        return dirs.Count>=2;
    }
    static int Sector(PaperModel.Face f)
    {
        Vector2 c=Vector2.zero;foreach(var v in f.Vertices)c+=v.UV;c/=f.Vertices.Count;
        var d=c-Center;
        float a=Mathf.Repeat(Mathf.Atan2(d.y,d.x)*Mathf.Rad2Deg-45f,360f);
        return Mathf.Clamp(Mathf.FloorToInt(a/45f),0,7);
    }
    static bool Point(PaperModel model,Vector2 uv,out Vector3 p)
    {
        p=default;bool got=false;
        foreach(var f in model.Faces)
        {
            if(!PaperCreases.Inside(f,uv)||!PaperCreases.TryMap(f,out var map))continue;
            var at=map.Map(uv);
            if(got&&(p-at).sqrMagnitude>1e-8f)return false;
            p=at;got=true;
        }
        return got;
    }
    static bool Split(PaperModel source,out PaperModel split,out int[] groups,
        out Vector3 pivot,out Vector3[] rays,out Quaternion[] frames)
    {
        split=source;groups=null;pivot=default;rays=new Vector3[8];frames=new Quaternion[8];
        var faces=new List<PaperModel.Face>(source.Faces);
        foreach(var d in new[]{Vector2.right,Vector2.up,new Vector2(1,1),new Vector2(1,-1)})
        {
            var next=new List<PaperModel.Face>();
            foreach(var f in faces)
            {
                if(!PaperCreases.TryMap(f,out var map))return false;
                var axis=(map.U*d.x+map.V*d.y).normalized;
                FoldSolver.Split(f,map.Map(Center),Vector3.Cross(axis,f.Normal).normalized,out var a,out var b);
                if(a!=null)next.Add(a);if(b!=null)next.Add(b);
            }
            faces=next;
            if(faces.Count>128)return false;
        }
        split=new PaperModel(faces,source.LayerSpacing);
        if(!Point(split,Center,out pivot))return false;
        var points=new Vector3[8];
        for(int i=0;i<8;i++)
        {
            if(!Point(split,UV[i],out points[i]))return false;
            rays[i]=(points[i]-pivot).normalized;
        }
        groups=new int[faces.Count];var count=new int[8];
        for(int i=0;i<8;i++)
        {
            if(Mathf.Abs(Vector3.Angle(rays[i],rays[(i+1)%8])-45f)>.05f||
                !PaperCornerFan.Frame(rays[i],rays[(i+1)%8],out frames[i]))return false;
        }
        for(int i=0;i<faces.Count;i++)
        {
            var f=faces[i];int g=Sector(f);groups[i]=g;count[g]++;
            var a=UV[g]-Center;var b=UV[(g+1)%8]-Center;float det=Cross(a,b);
            foreach(var v in f.Vertices)
            {
                var d=v.UV-Center;float u=Cross(d,b)/det,w=Cross(a,d)/det;
                if(u<-.0002f||w<-.0002f)return false;
                var expected=pivot+u*(points[g]-pivot)+w*(points[(g+1)%8]-pivot);
                // Reject additional non-flat folds inside a sector, rather
                // than overwriting them or flattening them by force.
                if((expected-v.Position).sqrMagnitude>1e-8f)return false;
            }
        }
        foreach(int n in count)if(n==0)return false;
        return true;
    }
    static bool Rays(Plan p,float a,float b,out Vector3[] r)
    {
        r=new Vector3[8];
        float ca=Mathf.Cos(a*Mathf.Deg2Rad),sa=Mathf.Sin(a*Mathf.Deg2Rad);
        float cb=Mathf.Cos(b*Mathf.Deg2Rad),sb=Mathf.Sin(b*Mathf.Deg2Rad);
        var d=new[]{sa*p.Y+ca*p.Z,sb*p.Y+cb*p.X,sa*p.Y-ca*p.Z,sb*p.Y-cb*p.X};
        for(int i=0;i<4;i++)
        {
            int k=(2*i+p.Offset)%8;r[k]=d[i].normalized;
            Vector3 m;
            if(a>89.999f&&b>89.999f)
            {
                // In the square-base limit the side rays form two exact
                // opposite bisectors, not four arbitrary near-coincident rays.
                var n=Vector3.Cross(p.Z,p.Y).normalized;
                m=(p.Y+(i<2?1:-1)*p.Branch*n).normalized;
            }
            else
            {
                var x=d[i].normalized;var y=d[(i+1)%4].normalized;
                float dot=Mathf.Clamp01(Vector3.Dot(x,y));
                var cross=Vector3.Cross(x,y);
                if(cross.sqrMagnitude<1e-12f)return false;
                m=((x+y)*(Mathf.Sqrt(.5f)/(1+dot))+
                    p.Branch*cross.normalized*Mathf.Sqrt(dot/(1+dot))).normalized;
            }
            r[(k+1)%8]=m;
        }
        return true;
    }
    static void Angles(Plan p,float angle,out float a,out float b)
    {
        float t=Mathf.Clamp01(angle/180f);float start=p.StartAngle/180f;
        if(start>.99999f||start<.00001f)
        {
            a=90f*t;
            float c=Mathf.Cos(a*Mathf.Deg2Rad);
            b=Mathf.Acos(Mathf.Clamp01(c*c))*Mathf.Rad2Deg;return;
        }
        if(t<=start)
        {
            float k=t/start;a=p.A*k;b=p.B*k;return;
        }
        float u=(t-start)/(1-start);
        a=Mathf.Lerp(p.A,90f,u);
        float oldCa=Mathf.Max(.000001f,Mathf.Cos(p.A*Mathf.Deg2Rad));
        float oldCb=Mathf.Max(0,Mathf.Cos(p.B*Mathf.Deg2Rad));
        float ratio=Mathf.Clamp01(oldCb/oldCa)*(1-u);
        b=Mathf.Acos(Mathf.Clamp01(Mathf.Cos(a*Mathf.Deg2Rad)*ratio))*Mathf.Rad2Deg;
    }
    static bool Rotations(Plan p,float angle,out Quaternion[] q)
    {
        q=new Quaternion[8];
        if(Mathf.Abs(angle-p.StartAngle)<.0001f)
        {for(int i=0;i<8;i++)q[i]=Quaternion.identity;return true;}
        Angles(p,angle,out float a,out float b);
        if(!Rays(p,a,b,out var r))return false;
        for(int i=0;i<8;i++)
        {
            if(!PaperCornerFan.Frame(r[i],r[(i+1)%8],out var frame))return false;
            q[i]=frame*Quaternion.Inverse(p.Frames[i]);
            if(Mathf.Abs(Vector3.Angle(r[i],r[(i+1)%8])-45f)>.03f)return false;
        }
        return true;
    }
    static bool Pose(Plan p,float angle,bool first,out PaperModel result)
    {
        result=p.Split;
        if(Mathf.Abs(angle-p.StartAngle)<.0001f)return true;
        if(!Rotations(p,angle,out var q))return false;
        var faces=PaperCornerFan.Pose(p.ContactState,p.Groups,q);
        if(!PaperCornerFan.Clear(p.ContactState,p.Groups,q,faces,first))return false;
        foreach(var s in p.ContactState.Seams)
            if((PaperCornerFan.Position(p.ContactState,q[p.Groups.Group[s.A]],s.P)-
                PaperCornerFan.Position(p.ContactState,q[p.Groups.Group[s.B]],s.R)).sqrMagnitude>1e-8f||
               (PaperCornerFan.Position(p.ContactState,q[p.Groups.Group[s.A]],s.Q)-
                PaperCornerFan.Position(p.ContactState,q[p.Groups.Group[s.B]],s.S)).sqrMagnitude>1e-8f)return false;
        if(angle>=179.999f||angle<=.001f)
        {
            if(!Rotations(p,Mathf.MoveTowards(angle,p.StartAngle,1f),out var before)||
                !PaperCornerFan.Space(p.ContactState,p.Groups,faces,q,before))return false;
        }
        result=new PaperModel(faces,p.Split.LayerSpacing);
        return Mathf.Abs(result.Area()-p.Original.Area())<Mathf.Max(.00002f,p.Original.Area()*.0001f);
    }
    static float Sweep(Plan p,float end)
    {
        float angle=p.StartAngle;int n=Mathf.CeilToInt(Mathf.Abs(angle-end)/2f);
        for(int i=0;i<n;i++)
        {
            float a=Mathf.MoveTowards(angle,end,2f);
            if(!Pose(p,a,i==0,out _))return angle;
            angle=a;
        }
        return angle;
    }
    static bool Matches(Plan p,Vector3[] actual)
    {
        if(!Rays(p,p.A,p.B,out var predicted))return false;
        for(int i=0;i<8;i++)if((predicted[i]-actual[i]).magnitude>.0005f)return false;
        return true;
    }
    internal static Plan Build(PaperTopology t,PaperPicker.Hit hit,Vector3 camera)
    {
        if(!hit.Valid||hit.Type!=PaperPicker.Kind.Corner||t.Model.Faces.Count>128||!HasRadialCreases(t))return null;
        // The entire-base operation is attached to the real common center,
        // not every random corner of a creased sheet.
        bool handle=(hit.UV-Center).sqrMagnitude<=1e-8f;
        foreach(var uv in UV)if((hit.UV-uv).sqrMagnitude<=1e-8f){handle=true;break;}
        if(!handle)return null;
        if(!Split(t.Model,out var split,out var groups,out var pivot,out var rays,out var frames))return null;
        var topology=new PaperTopology(split,null);
        var contacts=new PaperCornerFan.Fan{Source=split,Pivot=pivot,Seams=topology.Seams};
        PaperCornerFan.CacheContacts(contacts);
        var bodies=new PaperCornerFan.Motion{Group=groups,Count=8,Root=-1};
        var marks=new List<Vector4>();
        foreach(var s in topology.Seams)
            if(groups[s.A]!=groups[s.B])PaperCreases.Add(marks,s.U,s.V);
        Plan best=null;float bestRange=0;
        // Rotate the indexing so the pair approaching the closed diagonal
        // more slowly is A; either mirror uses the same equations.
        foreach(int offset in new[]{0,2})
        {
            Vector3 d0=rays[offset],d1=rays[(offset+2)%8],d2=rays[(offset+4)%8],d3=rays[(offset+6)%8];
            var sa=(d0+d2)*.5f;var sb=(d1+d3)*.5f;
            var za=(d0-d2)*.5f;var xb=(d1-d3)*.5f;
            float a=Mathf.Atan2(sa.magnitude,za.magnitude)*Mathf.Rad2Deg;
            float b=Mathf.Atan2(sb.magnitude,xb.magnitude)*Mathf.Rad2Deg;
            if(a>b+.03f)continue;
            if(sa.magnitude>.0001f&&sb.magnitude>.0001f&&Vector3.Dot(sa.normalized,sb.normalized)<.99999f)continue;
            bool flat=a<.03f&&b<.03f,closed=a>89.97f&&b>89.97f;
            var y=flat?Vector3.Cross(d0,d1).normalized:(sa.sqrMagnitude>sb.sqrMagnitude?sa:sb).normalized;
            if(flat&&Vector3.Dot(y,camera-pivot)<0)y=-y;
            if(y.sqrMagnitude<.99f)continue;
            int choices=closed?4:flat?2:1;
            for(int orient=0;orient<choices;orient++)
            {
                var yy=flat&&orient==1?-y:y;
                var x=xb.normalized;var z=za.normalized;
                if(closed)
                {
                    x=Vector3.ProjectOnPlane(rays[(offset+1)%8],yy).normalized*((orient&1)==0?1:-1);
                    z=Vector3.Cross(yy,x).normalized*((orient&2)==0?1:-1);
                }
                else
                {
                    if(x.sqrMagnitude<.99f)x=Vector3.Cross(z,yy).normalized;
                    if(z.sqrMagnitude<.99f)z=Vector3.Cross(yy,x).normalized;
                }
                if(x.sqrMagnitude<.99f||z.sqrMagnitude<.99f||
                    Mathf.Abs(Vector3.Dot(x,z))>.001f||Mathf.Abs(Vector3.Dot(x,yy))>.001f||
                    Mathf.Abs(Vector3.Dot(z,yy))>.001f)continue;
                foreach(int branch in new[]{-1,1})
                {
                    var p=new Plan{Original=t.Model,Split=split,Pivot=pivot,X=x,Y=yy,Z=z,
                        A=flat?0:closed?90:a,B=flat?0:closed?90:b,Offset=offset,Branch=branch,
                        StartAngle=flat?0:closed?180:a+b,Frames=frames,ContactState=contacts,Groups=bodies,Marks=marks};
                    if(!Matches(p,rays))continue;
                    p.MinAngle=Sweep(p,0);p.MaxAngle=Sweep(p,180);
                    float range=p.MaxAngle-p.MinAngle;
                    if(range>bestRange&&range>4&&(p.MinAngle<.1f||p.MaxAngle>179.9f)){best=p;bestRange=range;}
                    if(range>=179.9f)return p;
                }
            }
        }
        return best;
    }
    // Up opens the entire sheet, down collapses it. Angle is the fold
    // progress (0 flat, 180 flat-folded square base).
    internal static bool TryAngle(Plan p,float target,out PaperModel result,out float actual)
    {
        actual=Mathf.Clamp(target,p.MinAngle,p.MaxAngle);
        return Pose(p,actual,Mathf.Abs(actual-p.StartAngle)<2f,out result);
    }
}
