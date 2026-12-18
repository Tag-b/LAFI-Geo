using System.Drawing;

namespace HilbertAligned;

public sealed partial class Renderer
{
    void PutPlaneWindowName(Scene scene,PlaneInfo plane,PointF[] polygon,string label)
    {
        var others=scene.Planes.Where(p=>p!=plane).Select(p=>p.Vertices.Select(c=>Project(scene.P(c.ToString()))).ToArray()).ToArray();
        // Search the whole plane, preferring its exposed corners. A fixed
        // anchor can lie behind another window even in an otherwise clear view.
        foreach(double u in new[]{.16,.84,.3,.7,.5})foreach(double v in new[]{.16,.84,.3,.7,.5})
        {
            var a=polygon[0];var b=polygon[1];var d=polygon[3];
            var anchor=new PointF((float)(a.X+u*(b.X-a.X)+v*(d.X-a.X)),(float)(a.Y+u*(b.Y-a.Y)+v*(d.Y-a.Y)));
            try{Put(label,anchor,relationFont,"plane_name",8,false,p=>InsidePolygon(p,polygon)&&!others.Any(q=>InsidePolygon(p,q)));return;}
            catch(InvalidDataException){}
        }
        throw new InvalidDataException("Plane name has no unambiguous exposed region");
    }

    void DrawPlaneWindows(Scene scene)
    {
        if(!PlaneConfigurations.Is(scene))return;
        Color[] colors=[Color.FromArgb(35,90,155,205),Color.FromArgb(35,225,165,65),Color.FromArgb(35,105,180,145),Color.FromArgb(35,165,125,190)];
        for(int i=0;i<scene.Planes.Count;i++)
        {
            var polygon=scene.Planes[i].Vertices.Select(c=>Project(scene.P(c.ToString()))).ToArray();
            double area=Math.Abs(Enumerable.Range(0,4).Sum(j=>(double)polygon[j].X*polygon[(j+1)%4].Y-(double)polygon[(j+1)%4].X*polygon[j].Y))*.5;
            if(area<6500)throw new InvalidDataException("Plane window projects too small or edge-on");
            if(scene.Parameters["plane_fill"]==1){using var brush=new SolidBrush(colors[i]);g.FillPolygon(brush,polygon);}
            var vertices=scene.Planes[i].Vertices.Select(c=>scene.P(c.ToString())).ToArray();
            var center=vertices.Aggregate(new V(0,0,0),(a,b)=>a+b)*.25;
            static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
            var n=Cross(vertices[1]-vertices[0],vertices[3]-vertices[0]);
            for(int j=0;j<i;j++)
            {
                var q=scene.Planes[j].Vertices.Select(c=>scene.P(c.ToString())).ToArray();
                var m=Cross(q[1]-q[0],q[3]-q[0]);
                if(Math.Abs(Dot(n,m))/(n.Norm*m.Norm)<1-1e-8)continue;
                var c=q.Aggregate(new V(0,0,0),(a,b)=>a+b)*.25;
                if(Distance(Project(center),Project(c))<48)throw new InvalidDataException("Parallel plane windows overlap too much in projection");
            }
        }
    }
}
