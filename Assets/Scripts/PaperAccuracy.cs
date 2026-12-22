using System.Collections.Generic;
using UnityEngine;

// Evaluation is independent of instruction progress, undo count, camera,
// chosen colour, hints, and the number/order of polygon fragments.
public static class PaperAccuracy
{
    public struct Result
    {
        public float crease,angle,shape,cleanliness;
        public float Score=>40*crease+25*angle+25*shape+10*cleanliness;
        public string Grade=>Score>=95?"A":Score>=85?"B":Score>=70?"C":Score>=55?"D":Score>=40?"E":"F";
    }
    const float DistanceTolerance=.035f;
    const float AngleTolerance=35f;
    struct Line
    {
        internal Vector2 a,b;
        internal float angle;
        internal float Length=>(b-a).magnitude;
    }
    struct Sample
    {
        internal Vector3 position,normal;
    }
    static List<Line> Marks(PaperInstructionState state)
    {
        var lines=new List<Line>();
        foreach(var m in PaperCreases.Merge(state.creases,null))
        {
            var a=new Vector2(m.x,m.y);var b=new Vector2(m.z,m.w);
            if((a-b).sqrMagnitude>1e-10f)lines.Add(new Line{a=a,b=b});
        }
        return lines;
    }
    static List<Line> Hinges(PaperModel model,IReadOnlyList<Vector4> marks)
    {
        var lines=new List<Line>();
        foreach(var seam in new PaperTopology(model,marks).Seams)
        {
            if(!seam.Crease||PaperTopology.Boundary(seam.U,seam.V))continue;
            var a=model.Faces[seam.A];var b=model.Faces[seam.B];
            lines.Add(new Line{a=seam.U,b=seam.V,angle=Vector3.Angle(a.Normal,b.Normal)});
        }
        return lines;
    }
    static float Distance(Vector2 p,Line l)
    {
        var d=l.b-l.a;
        return (p-l.a-d*Mathf.Clamp01(Vector2.Dot(p-l.a,d)/Mathf.Max(d.sqrMagnitude,1e-12f))).magnitude;
    }
    static float Quality(float distance)
    {
        // Full credit within 0.25% of sheet width; smooth falloff thereafter.
        return 1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.0025f,DistanceTolerance,distance));
    }
    static float Coverage(List<Line> reference,List<Line> actual,bool angles)
    {
        if(reference.Count==0)return 1;
        if(actual.Count==0)return 0;
        float sum=0,total=0;
        foreach(var l in reference)
        {
            int steps=Mathf.Max(1,Mathf.CeilToInt(l.Length/.0125f));
            float weight=l.Length/steps;var direction=(l.b-l.a).normalized;
            for(int i=0;i<steps;i++)
            {
                var point=Vector2.Lerp(l.a,l.b,(i+.5f)/steps);
                float best=0,bestAngle=0;
                foreach(var candidate in actual)
                {
                    float parallel=Mathf.Abs(Vector2.Dot(direction,(candidate.b-candidate.a).normalized));
                    float q=Quality(Distance(point,candidate))*Mathf.InverseLerp(.90f,.998f,parallel);
                    float aq=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(2,AngleTolerance,Mathf.Abs(l.angle-candidate.angle)));
                    if(q>best+1e-6f||(Mathf.Abs(q-best)<=1e-6f&&aq>bestAngle))
                    {best=q;bestAngle=aq;}
                }
                sum+=weight*(angles?best*bestAngle:best);total+=weight;
            }
        }
        return total>1e-8f?Mathf.Clamp01(sum/total):1;
    }
    static bool At(PaperModel m,Vector2 uv,float size,out Sample sample)
    {
        sample=default;int i=PaperInstructionCapture.FaceAtUV(m,uv);
        if(i<0||!PaperCreases.TryMap(m.Faces[i],out var map))return false;
        var f=m.Faces[i];
        sample=new Sample{position=map.Map(uv)/size,normal=f.Normal};
        return true;
    }
    // Horn's proper rigid alignment (no reflection or scaling). Jacobi
    // diagonalization of the symmetric 4x4 matrix avoids a fragile power
    // iteration at 180 degrees or on a planar folded sheet.
    static Quaternion Fit(List<Sample> reference,List<Sample> actual,Vector3 r,Vector3 a)
    {
        double[,] h=new double[3,3];
        for(int i=0;i<reference.Count;i++)
        {
            var x=actual[i].position-a;var y=reference[i].position-r;
            for(int j=0;j<3;j++)for(int k=0;k<3;k++)h[j,k]+=x[j]*y[k];
        }
        double xx=h[0,0],xy=h[0,1],xz=h[0,2],yx=h[1,0],yy=h[1,1],yz=h[1,2],zx=h[2,0],zy=h[2,1],zz=h[2,2];
        double[,] m={{xx+yy+zz,yz-zy,zx-xz,xy-yx},
            {yz-zy,xx-yy-zz,xy+yx,zx+xz},{zx-xz,xy+yx,-xx+yy-zz,yz+zy},
            {xy-yx,zx+xz,yz+zy,-xx-yy+zz}};
        double[,] v=new double[4,4];for(int i=0;i<4;i++)v[i,i]=1;
        for(int sweep=0;sweep<40;sweep++)
        {
            int p=0,q=1;double largest=0;
            for(int j=0;j<4;j++)for(int k=j+1;k<4;k++)
                if(System.Math.Abs(m[j,k])>largest){largest=System.Math.Abs(m[j,k]);p=j;q=k;}
            if(largest<1e-12)break;
            double theta=.5*System.Math.Atan2(2*m[p,q],m[q,q]-m[p,p]);
            double c=System.Math.Cos(theta),s=System.Math.Sin(theta);
            double pp=m[p,p],qq=m[q,q],pq=m[p,q];
            for(int k=0;k<4;k++)
            {
                if(k!=p&&k!=q)
                {
                    double kp=m[k,p],kq=m[k,q];
                    m[k,p]=m[p,k]=c*kp-s*kq;m[k,q]=m[q,k]=s*kp+c*kq;
                }
                double vp=v[k,p],vq=v[k,q];v[k,p]=c*vp-s*vq;v[k,q]=s*vp+c*vq;
            }
            m[p,p]=c*c*pp-2*s*c*pq+s*s*qq;m[q,q]=s*s*pp+2*s*c*pq+c*c*qq;m[p,q]=m[q,p]=0;
        }
        int best=0;for(int i=1;i<4;i++)if(m[i,i]>m[best,best])best=i;
        return new Quaternion((float)v[1,best],(float)v[2,best],(float)v[3,best],(float)v[0,best]).normalized;
    }
    static float Shape(PaperModel target,PaperModel live,float targetSize,float liveSize,int n=15)
    {
        var reference=new List<Sample>();var actual=new List<Sample>();
        Vector3 r=Vector3.zero,a=Vector3.zero;
        for(int x=0;x<n;x++)for(int y=0;y<n;y++)
        {
            // Offset grid avoids sampling exactly on the symmetric creases.
            var uv=new Vector2((x+.371f)/n,(y+.619f)/n);
            if(!At(target,uv,targetSize,out var first)||!At(live,uv,liveSize,out var second))continue;
            reference.Add(first);actual.Add(second);r+=first.position;a+=second.position;
        }
        int count=reference.Count;if(count<3)return 0;
        r/=count;a/=count;var rotation=Fit(reference,actual,r,a);
        float squared=0,normal=0;
        for(int i=0;i<count;i++)
        {
            var expected=reference[i];var observed=actual[i];
            squared+=(rotation*(observed.position-a)-(expected.position-r)).sqrMagnitude;
            float dot=Mathf.Clamp(Vector3.Dot(expected.normal,rotation*observed.normal),-1,1);
            normal+=(dot+1)*.5f;
        }
        float rms=Mathf.Sqrt(squared/count);
        float position=1-Mathf.SmoothStep(0,1,Mathf.InverseLerp(.003f,.12f,rms));
        return Mathf.Clamp01((.85f*position+.15f*normal/count)*count/(n*n));
    }
    // Lightweight, pose-invariant comparison for occasional character reactions.
    // The full 15x15 final grading algorithm and all its weights remain unchanged.
    internal static int ClassifyStep(PaperInstruction instruction,int index,PaperModel before,PaperModel after,float liveSize)
    {
        if(!instruction||index<0||index>=instruction.steps.Count||before==null||after==null||
            instruction.paperSize<=0||liveSize<=0)return 0;
        var step=instruction.steps[index];
        if(step==null||step.action==PaperInstructionAction.FlipPaper||step.afterState==null)return 0;
        var target=step.afterState.ToModel();
        if(target.Faces.Count==0)return 0;
        float oldSimilarity=Shape(target,before,instruction.paperSize,liveSize,9);
        float similarity=Shape(target,after,instruction.paperSize,liveSize,9);
        float change=similarity-oldSimilarity;
        // Only praise a meaningful improvement near the intended result.
        if(similarity>=.90f&&change>=.025f)return 1;
        // A clearly worse shape is a useful signal. Be silent for uncertain
        // cases or improvements, even if an earlier step was imperfect.
        if(similarity<=.72f&&change<=-.05f)return -1;
        // Also detect a genuinely unrelated action from the correct start pose.
        var prior=instruction.BeforeStep(index);
        if(prior!=null&&similarity<=.65f&&change<=.01f&&
            Shape(prior.ToModel(),before,instruction.paperSize,liveSize,9)>=.90f)return -1;
        return 0;
    }
    public static bool TryEvaluate(PaperInstruction reference,PaperInstructionState live,float liveSize,out Result result)
    {
        result=default;
        if(!reference||reference.steps==null||reference.steps.Count==0||live==null||
            reference.FinalState==null||reference.paperSize<=0||liveSize<=0)return false;
        var target=reference.FinalState;var a=target.ToModel();var b=live.ToModel();
        if(a.Faces.Count==0||b.Faces.Count==0)return false;
        var refMarks=Marks(target);var liveMarks=Marks(live);
        var refHinges=Hinges(a,target.creases);var liveHinges=Hinges(b,live.creases);
        result.crease=Coverage(refMarks,liveMarks,false);
        result.cleanliness=Coverage(liveMarks,refMarks,false);
        result.angle=refHinges.Count==0?1:Coverage(refHinges,liveHinges,true);
        result.shape=Shape(a,b,reference.paperSize,liveSize);
        return true;
    }
}
