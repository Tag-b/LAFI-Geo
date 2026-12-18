using System.Drawing;

namespace HilbertAligned;

public record ProjectionQuality(int CheckedPointEdges,int CheckedEdgePairs,double MinimumNonincidentPointEdgePixels,double MinimumDistinctPointPixels);

public sealed partial class Renderer
{
    public ProjectionQuality? ProjectionAudit {get;private set;}
    static double Dot(V a,V b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    static double LineGap3(V p,V a,V b)
    {
        var u=b-a;double n=Dot(u,u);double t=n<1e-10?0:Math.Clamp(Dot(p-a,u)/n,0,1);
        return (p-(a+u*t)).Norm;
    }
    void CheckProjection(Scene scene)
    {
        int pointEdges=0,edgePairs=0;double minGap=10000,minPoints=10000;
        var points=NaturalPolicy.PointGroups(scene).Where(_=>PlaneConfigurations.ShowsVertices(scene)).Select(g=>g[0]).ToArray();
        var edges=scene.Strokes.Where(s=>s.Points.Length==2&&(s.Points[1]-s.Points[0]).Norm>1e-7).ToArray();
        foreach(var p in points)foreach(var edge in edges)
        {
            V a=edge.Points[0],b=edge.Points[1];
            if(LineGap3(p.Position,a,b)<1e-6)continue;
            var q=Project(p.Position);var pa=Project(a);var pb=Project(b);double ux=pb.X-pa.X,uy=pb.Y-pa.Y,n=ux*ux+uy*uy;
            if(n<100)continue;
            double t=((q.X-pa.X)*ux+(q.Y-pa.Y)*uy)/n;if(t<.04||t>.96)continue;
            double gap=PointSegmentGap(q,pa,pb);pointEdges++;minGap=Math.Min(minGap,gap);
            if(gap<6)throw new InvalidDataException("Projection puts a point on an unrelated edge: "+p.Name);
        }
        for(int i=0;i<points.Length;i++)for(int j=0;j<i;j++)
        {
            double gap=Distance(Project(points[i].Position),Project(points[j].Position));minPoints=Math.Min(minPoints,gap);
            if(gap<14)throw new InvalidDataException("Projection merges distinct physical points");
        }
        for(int i=0;i<edges.Length;i++)for(int j=0;j<i;j++)
        {
            var a=edges[i].Points;var b=edges[j].Points;
            // Real collinear/shared pieces are intentional; distinct spatial
            // lines projected on one another are not.
            V u=a[1]-a[0];double un=u.Norm;
            bool Collinear(V p)=>((p-a[0])-u*(Dot(p-a[0],u)/(un*un))).Norm<1e-6;
            if(Collinear(b[0])&&Collinear(b[1]))continue;
            var a0=Project(a[0]);var a1=Project(a[1]);var b0=Project(b[0]);var b1=Project(b[1]);
            double dx=a1.X-a0.X,dy=a1.Y-a0.Y,len=Math.Sqrt(dx*dx+dy*dy);if(len<18)continue;
            double Cross(PointF p)=>Math.Abs(dx*(p.Y-a0.Y)-dy*(p.X-a0.X))/len;
            if(Cross(b0)>3||Cross(b1)>3)continue;
            double Along(PointF p)=>((p.X-a0.X)*dx+(p.Y-a0.Y)*dy)/len;
            double lo=Math.Max(0,Math.Min(Along(b0),Along(b1))),hi=Math.Min(len,Math.Max(Along(b0),Along(b1)));edgePairs++;
            if(hi-lo>18)throw new InvalidDataException("Distinct spatial edges overlap in projection");
        }
        ProjectionAudit=new(pointEdges,edgePairs,minGap,minPoints);
    }
}
