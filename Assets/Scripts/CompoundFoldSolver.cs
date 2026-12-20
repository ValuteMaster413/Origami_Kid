using System.Collections.Generic;
using UnityEngine;

// Local rigid reverse fold. A fold can involve any number of polygon fragments.
// Bodies stay fixed; the two tip groups rotate about separate axes meeting at
// the spine. This solves the endpoint, not the continuous four-hinge motion.
public static class CompoundFoldSolver
{
    private const float E = PaperModel.Epsilon;
    private const float Join = 0.00012f;

    private sealed class Seam
    {
        public int A, B;
        public Vector3 P, Q, R, S; // corresponding endpoints, on A and B
    }

    private sealed class Piece
    {
        public PaperModel.Face Face;
        public int Source;
        public int Domain; // bit 0 = stationary, bit 1 = rotation A, bit 2 = rotation B
    }

    private sealed class Link
    {
        public int A, B;
        public int[] Supports = new int[3];
    }

    private sealed class Choice
    {
        public Seam Seam;
        public int A, B;
        public Vector3 Pivot, Spine;
        public float Distance;
    }

    public static bool TryReverse(PaperModel model, int seed, Vector3 grab, Vector3 origin,
        Vector3 axis, Vector3 side, bool outside, out PaperModel result,
        out Vector3 secondOrigin, out Vector3 secondAxis, out string reason)
    {
        result = model; secondOrigin = origin; secondAxis = axis;
        reason = "Grab a tip and drag across its existing folded spine.";
        if (seed < 0 || seed >= model.Faces.Count || axis.sqrMagnitude < E*E ||
            side.sqrMagnitude < E*E) return false;

        var reference = model.Faces[seed];
        Vector3 n = reference.Normal;
        side = Vector3.ProjectOnPlane(side, n).normalized;
        axis = Vector3.ProjectOnPlane(axis, n).normalized;
        if (side.sqrMagnitude < .99f || axis.sqrMagnitude < .99f ||
            Mathf.Abs(Vector3.Dot(axis,side)) > .0001f) return false;
        // Exact position on the selected panel, independent of render offsets.
        origin -= n * Vector3.Dot(origin-reference.Vertices[0].Position,n);

        var seams = BuildSeams(model.Faces);
        var groupA = SmoothGroup(model, seams, seed);
        var choices = new List<Choice>();
        foreach (var seam in seams)
        {
            if (groupA[seam.A] == groupA[seam.B]) continue;
            bool first = groupA[seam.A];
            int a = first ? seam.A : seam.B;
            int b = first ? seam.B : seam.A;
            Vector3 p = first ? seam.P : seam.R, q = first ? seam.Q : seam.S;
            float dp = Vector3.Dot(p-origin,side), dq = Vector3.Dot(q-origin,side);
            if ((dp > Join && dq > Join) || (dp < -Join && dq < -Join)) continue;
            if (Mathf.Abs(dp-dq) < E) continue;
            float t = dp/(dp-dq);
            if (t < -.001f || t > 1.001f) continue;
            Vector3 pivot = Vector3.LerpUnclamped(p,q,t);
            Vector3 spine = (q-p).normalized;
            if (Vector3.Dot(spine,side) < 0) spine = -spine;
            if (Vector3.Dot(spine,side) < .001f) continue;
            choices.Add(new Choice { Seam=seam,A=a,B=b,Pivot=pivot,Spine=spine,
                Distance=(pivot-grab).sqrMagnitude });
        }
        choices.Sort((x,y)=>x.Distance.CompareTo(y.Distance));
        foreach (var c in choices)
        {
            var groupB = SmoothGroup(model,seams,c.B);
            if (TryCandidate(model,groupA,groupB,c,axis,side,outside,
                    out result,out secondAxis,out reason))
            {
                secondOrigin=c.Pivot;
                return true;
            }
        }
        return false;
    }

    private static bool TryCandidate(PaperModel model, bool[] groupA, bool[] groupB,
        Choice c, Vector3 axisA, Vector3 sideA, bool outside,
        out PaperModel result, out Vector3 axisB, out string reason)
    {
        result=model; axisB=axisA;
        reason="The selected crease cannot form a rigid reverse fold.";
        Vector3 pivot=c.Pivot, spine=c.Spine;
        var faceA=model.Faces[c.A]; var faceB=model.Faces[c.B];
        // Radial directions point from the material spine into each body.
        Vector3 radialA=Vector3.ProjectOnPlane(Center(faceA)-pivot,spine).normalized;
        Vector3 radialB=Vector3.ProjectOnPlane(Center(faceB)-pivot,spine).normalized;
        if (radialA.sqrMagnitude<.99f || radialB.sqrMagnitude<.99f) return false;
        float radialDot=Vector3.Dot(radialA,radialB);
        if (radialDot < -.99999f) { reason="Fold the paper first; the two panels are completely open."; return false; }
        axisB=(spine*Vector3.Dot(axisA,spine)+radialB*Vector3.Dot(axisA,radialA)).normalized;
        Vector3 sideB=(spine*Vector3.Dot(sideA,spine)+radialB*Vector3.Dot(sideA,radialA)).normalized;
        if (axisB.sqrMagnitude<.99f || sideB.sqrMagnitude<.99f) return false;

        // Both tip rotations must preserve the same spine point. The second
        // solution is the reflection of its unit direction in the plane of
        // the two new hinges. No translation or change in material lengths.
        bool closed=(radialA-radialB).sqrMagnitude<1e-10f;
        Vector3 newSpine;
        if (closed)
        {
            newSpine=2f*Vector3.Dot(spine,axisA)*axisA-spine;
            axisB=axisA;
        }
        else
        {
            Vector3 hingePlane=Vector3.Cross(axisA,axisB);
            float length=hingePlane.magnitude;
            if(length<1e-8f) {reason="The new crease is too nearly parallel to the spine.";return false;}
            hingePlane/=length;
            newSpine=(spine-2f*Vector3.Dot(spine,hingePlane)*hingePlane).normalized;
            // With fixed body panels, a chosen crease determines which side
            // of the pocket the new spine enters. Do not silently swap modes.
            float pocket=Vector3.Dot(newSpine,(radialA+radialB).normalized);
            if ((!outside && pocket < -.0005f) || (outside && pocket > .0005f))
            {
                reason=outside ? "This crease points into the pocket. Drag the tip outward."
                               : "This crease points outside the pocket. Drag the tip inward.";
                return false;
            }
        }
        if((newSpine-spine).sqrMagnitude<1e-8f) return false;
        Quaternion qa=RotationTo(axisA,spine,newSpine), qb=RotationTo(axisB,spine,newSpine);
        if((qa*spine-newSpine).magnitude>Join || (qb*spine-newSpine).magnitude>Join) return false;

        var rotations=new[]{Quaternion.identity,qa,qb};
        var pieces=new List<Piece>();
        bool tipA=false,bodyA=false,tipB=false,bodyB=false;
        for(int i=0;i<model.Faces.Count;i++)
        {
            var f=model.Faces[i];
            bool a=groupA[i], b=groupB[i];
            // Split additional layers only in one of the hinge planes.
            // Their movement is determined by their material connections.
            bool planeA=InPlane(f,pivot,faceA.Normal);
            bool planeB=InPlane(f,pivot,faceB.Normal);
            if(!a && !b && !planeA && !planeB)
            { pieces.Add(new Piece{Face=f,Source=i,Domain=7}); continue; }
            Vector3 cut=b || (!a && !planeA) ? sideB : sideA;
            FoldSolver.Split(f,pivot,cut,out var pos,out var neg);
            if(pos!=null)
            {
                pieces.Add(new Piece{Face=pos,Source=i,Domain=a?2:b?4:7});
                tipA|=a; tipB|=b;
            }
            if(neg!=null)
            {
                pieces.Add(new Piece{Face=neg,Source=i,Domain=a||b?1:7});
                bodyA|=a; bodyB|=b;
            }
        }
        if(!tipA || !tipB || !bodyA || !bodyB)
        {reason="The new crease must divide both connected sides of the spine.";return false;}

        // Select the rigid motion of attached fragments by matching their
        // shared material edge endpoints, including T junctions. No face
        // count limit and no assumption that one polygon equals one layer.
        var raw=new List<PaperModel.Face>();
        var domains=new int[pieces.Count];
        for(int i=0;i<pieces.Count;i++){raw.Add(pieces[i].Face);domains[i]=pieces[i].Domain;}
        var links=new List<Link>();
        foreach(var seam in BuildSeams(raw))
        {
            var link=new Link{A=seam.A,B=seam.B};
            for(int i=0;i<3;i++) for(int j=0;j<3;j++)
            {
                Vector3 p=Move(seam.P,pivot,rotations[i]),q=Move(seam.Q,pivot,rotations[i]);
                Vector3 r=Move(seam.R,pivot,rotations[j]),s=Move(seam.S,pivot,rotations[j]);
                if((p-r).sqrMagnitude<=Join*Join && (q-s).sqrMagnitude<=Join*Join)
                    link.Supports[i]|=1<<j;
            }
            links.Add(link);
        }
        // Prevent disconnected material from being moved without a valid seam.
        int budget=4096;
        if(!Assign(domains,links,ref budget))
        {reason="Other folds constrain the tip; these hinges cannot move without tearing.";return false;}

        var folded=new List<PaperModel.Face>();
        var motion=new int[pieces.Count];
        for(int i=0;i<pieces.Count;i++)
        {
            int m=domains[i]==1?0:domains[i]==2?1:2;
            motion[i]=m;
            folded.Add(m==0?raw[i]:raw[i].Rotate(pivot,rotations[m]));
        }
        var candidate=new PaperModel(folded,model.LayerSpacing);
        if(Mathf.Abs(candidate.Area()-model.Area())>Mathf.Max(.00001f,model.Area()*.0001f))
        {reason="Material area changed.";return false;}
        if(!SeamsIntact(folded))
        {reason="A shared material edge would separate.";return false;}
        // Test the endpoint for transverse crossings, not temporary touching
        // at the hinge. The continuous opening path is not yet simulated.
        for(int i=0;i<folded.Count;i++) for(int j=i+1;j<folded.Count;j++)
            if(motion[i]!=motion[j] && Crosses(folded[i],folded[j]))
            {reason="The resulting tip intersects another panel.";return false;}

        if(closed)
            ArrangeClosedLayers(raw,folded,motion,pivot,faceA,faceB,model.LayerSpacing,outside);
        else
            SeparatePlanarContacts(raw,folded,motion,pivot,faceA,faceB,radialA,radialB,
                model.LayerSpacing,outside);
        // Do not retain provisional cuts on unrelated stationary sheets.
        // Recombine two fragments if both underwent exactly the same motion
        // and have the same render-only offset.
        var compact=new List<PaperModel.Face>();
        for(int i=0;i<folded.Count;i++)
        {
            if(i+1<folded.Count && pieces[i].Source==pieces[i+1].Source &&
                motion[i]==motion[i+1] &&
                (folded[i].VisualOffset-folded[i+1].VisualOffset).sqrMagnitude<1e-12f)
            {
                var original=model.Faces[pieces[i].Source];
                if(motion[i]!=0)original=original.Rotate(pivot,rotations[motion[i]]);
                compact.Add(original.WithOffset(folded[i].VisualOffset));i++;
            }
            else compact.Add(folded[i]);
        }
        result=new PaperModel(compact,model.LayerSpacing);
        return true;
    }

    private static Quaternion RotationTo(Vector3 axis,Vector3 from,Vector3 to)
    {
        Vector3 a=Vector3.ProjectOnPlane(from,axis), b=Vector3.ProjectOnPlane(to,axis);
        return Quaternion.AngleAxis(Vector3.SignedAngle(a,b,axis),axis);
    }
    private static Vector3 Move(Vector3 p,Vector3 pivot,Quaternion q) => pivot+q*(p-pivot);
    private static Vector3 Center(PaperModel.Face f)
    {
        Vector3 sum=Vector3.zero; foreach(var v in f.Vertices)sum+=v.Position;
        return sum/f.Vertices.Count;
    }
    private static bool InPlane(PaperModel.Face f,Vector3 p,Vector3 n)
    {
        if(Mathf.Abs(Vector3.Dot(f.Normal,n))<.99999f)return false;
        foreach(var v in f.Vertices)if(Mathf.Abs(Vector3.Dot(v.Position-p,n))>Join)return false;
        return true;
    }
    private static bool[] SmoothGroup(PaperModel model,List<Seam> seams,int start)
    {
        var seen=new bool[model.Faces.Count];
        var queue=new Queue<int>();seen[start]=true;queue.Enqueue(start);
        while(queue.Count>0)
        {
            int a=queue.Dequeue();
            foreach(var s in seams)
            {
                int b=s.A==a?s.B:s.B==a?s.A:-1;
                if(b<0||seen[b])continue;
                if(Vector3.Dot(model.Faces[start].Normal,model.Faces[b].Normal)<.99999f)continue;
                if(!InPlane(model.Faces[b],model.Faces[start].Vertices[0].Position,model.Faces[start].Normal))continue;
                seen[b]=true;queue.Enqueue(b);
            }
        }
        return seen;
    }
    private static List<Seam> BuildSeams(IReadOnlyList<PaperModel.Face> faces)
    {
        var result=new List<Seam>();
        for(int a=0;a<faces.Count;a++) for(int b=a+1;b<faces.Count;b++)
        {
            var av=faces[a].Vertices;var bv=faces[b].Vertices;
            for(int i=0;i<av.Count;i++) for(int j=0;j<bv.Count;j++)
            {
                var p=av[i];var q=av[(i+1)%av.Count];var r=bv[j];var s=bv[(j+1)%bv.Count];
                Vector2 d=q.UV-p.UV,e=s.UV-r.UV;
                float len=d.magnitude;if(len<E||e.sqrMagnitude<E*E)continue;
                d/=len; Vector2 u=r.UV-p.UV,v=s.UV-p.UV;
                if(Mathf.Abs(d.x*u.y-d.y*u.x)>E||Mathf.Abs(d.x*v.y-d.y*v.x)>E)continue;
                float lo=Mathf.Max(0,Mathf.Min(Vector2.Dot(u,d),Vector2.Dot(v,d)));
                float hi=Mathf.Min(len,Mathf.Max(Vector2.Dot(u,d),Vector2.Dot(v,d)));
                if(hi-lo<=E)continue;
                Vector2 x=Vector2.Lerp(p.UV,q.UV,lo/len), y=Vector2.Lerp(p.UV,q.UV,hi/len);
                result.Add(new Seam{A=a,B=b,P=Vector3.Lerp(p.Position,q.Position,lo/len),
                    Q=Vector3.Lerp(p.Position,q.Position,hi/len),
                    R=Vector3.Lerp(r.Position,s.Position,Vector2.Dot(x-r.UV,e)/e.sqrMagnitude),
                    S=Vector3.Lerp(r.Position,s.Position,Vector2.Dot(y-r.UV,e)/e.sqrMagnitude)});
            }
        }
        return result;
    }
    private static bool SeamsIntact(IReadOnlyList<PaperModel.Face> faces)
    {
        foreach(var seam in BuildSeams(faces))
            if((seam.P-seam.R).sqrMagnitude>Join*Join || (seam.Q-seam.S).sqrMagnitude>Join*Join)return false;
        return true;
    }
    private static bool Assign(int[] domains,List<Link> links,ref int budget)
    {
        if(--budget<0)return false;
        bool changed;
        do
        {
            changed=false;
            foreach(var link in links)
            {
                int da=domains[link.A],db=domains[link.B],a=0,b=0;
                for(int i=0;i<3;i++)if((da&(1<<i))!=0)
                {
                    int options=link.Supports[i]&db;
                    if(options!=0){a|=1<<i;b|=options;}
                }
                if(a==0||b==0)return false;
                if(a!=da||b!=db){changed=true;domains[link.A]=a;domains[link.B]=b;}
            }
        }while(changed);
        int next=-1;
        for(int i=0;i<domains.Length;i++)if((domains[i]&(domains[i]-1))!=0){next=i;break;}
        if(next<0)return true;
        for(int bit=1;bit<=4;bit<<=1)if((domains[next]&bit)!=0)
        {
            var copy=(int[])domains.Clone();copy[next]=bit;
            if(Assign(copy,links,ref budget)){System.Array.Copy(copy,domains,domains.Length);return true;}
        }
        return false;
    }
    private static bool Crosses(PaperModel.Face a,PaperModel.Face b)
    {
        if(Vector3.Cross(a.Normal,b.Normal).sqrMagnitude<1e-8f)return false;
        return EdgesCross(a,b)||EdgesCross(b,a);
    }
    private static bool EdgesCross(PaperModel.Face a,PaperModel.Face b)
    {
        Vector3 n=b.Normal,o=b.Vertices[0].Position;
        for(int i=0;i<a.Vertices.Count;i++)
        {
            Vector3 p=a.Vertices[i].Position,q=a.Vertices[(i+1)%a.Vertices.Count].Position;
            float d=Vector3.Dot(p-o,n),e=Vector3.Dot(q-o,n);
            if(!((d>Join&&e< -Join)||(e>Join&&d< -Join)))continue;
            Vector3 hit=Vector3.Lerp(p,q,d/(d-e));bool inside=true;
            for(int j=0;j<b.Vertices.Count;j++)
            {
                Vector3 x=b.Vertices[j].Position,y=b.Vertices[(j+1)%b.Vertices.Count].Position;
                if(Vector3.Dot(Vector3.Cross((y-x).normalized,hit-x),n)<=Join){inside=false;break;}
            }
            if(inside)return true;
        }
        return false;
    }

    private struct Layer
    {
        public int Index;
        public float Key;
        public bool Moving;
    }
    private static void ArrangeClosedLayers(List<PaperModel.Face> raw,List<PaperModel.Face> folded,
        int[] motion,Vector3 pivot,PaperModel.Face a,PaperModel.Face b,float spacing,bool outside)
    {
        Vector3 n=a.Normal;
        float center=(Vector3.Dot(a.VisualOffset,n)+Vector3.Dot(b.VisualOffset,n))*.5f;
        spacing=Mathf.Max(spacing,E*2);
        var layers=new List<Layer>();
        float min=0,max=0,extent=1;
        for(int i=0;i<raw.Count;i++)
        {
            if(!InPlane(raw[i],pivot,n)||!InPlane(folded[i],pivot,n))continue;
            float h=(Vector3.Dot(raw[i].VisualOffset,n)-center)/spacing;
            if(motion[i]==0){min=Mathf.Min(min,h);max=Mathf.Max(max,h);}
            else extent=Mathf.Max(extent,Mathf.Abs(h));
        }
        for(int i=0;i<raw.Count;i++)
        {
            if(!InPlane(raw[i],pivot,n)||!InPlane(folded[i],pivot,n))continue;
            float h=(Vector3.Dot(raw[i].VisualOffset,n)-center)/spacing;
            bool moving=motion[i]!=0;
            float key=h;
            if(moving)
                key=outside?(h>=0?max+2-h/(extent+1):min-2-h/(extent+1)):-.24f*h/extent;
            layers.Add(new Layer{Index=i,Key=key,Moving=moving});
        }
        layers.Sort((x,y)=>{
            int k=x.Key.CompareTo(y.Key);if(k!=0)return k;
            k=x.Moving.CompareTo(y.Moving);return k!=0?k:x.Index.CompareTo(y.Index);
        });
        int rank=0;var ranks=new int[layers.Count];
        for(int i=1;i<layers.Count;i++)
        {
            if(Mathf.Abs(layers[i].Key-layers[i-1].Key)>.0001f||layers[i].Moving!=layers[i-1].Moving)rank++;
            ranks[i]=rank;
        }
        for(int i=0;i<layers.Count;i++)
        {
            int index=layers[i].Index;
            folded[index]=folded[index].WithOffset(n*(center+(ranks[i]-rank*.5f)*spacing));
        }
    }

    // When the tip lies directly on a body plane (e.g. perpendicular crease),
    // keep the visual thickness on the requested side of that body.
    private static void SeparatePlanarContacts(List<PaperModel.Face> raw,List<PaperModel.Face> folded,
        int[] motion,Vector3 pivot,PaperModel.Face a,PaperModel.Face b,
        Vector3 radialA,Vector3 radialB,float spacing,bool outside)
    {
        for(int i=0;i<folded.Count;i++)
        {
            if(motion[i]==0)continue;
            var basis=motion[i]==1?a:b;
            Vector3 other=motion[i]==1?radialB:radialA;
            Vector3 n=basis.Normal;
            if(!InPlane(raw[i],pivot,n)||!InPlane(folded[i],pivot,n))continue;
            float interior=Mathf.Sign(Vector3.Dot(other,n));
            if(outside)interior=-interior;
            float body=Vector3.Dot(basis.VisualOffset,n);
            float h=Vector3.Dot(folded[i].VisualOffset,n);
            if(interior*(h-body)<spacing)
                folded[i]=folded[i].WithOffset(folded[i].VisualOffset+n*(body+interior*spacing-h));
        }
    }
}
