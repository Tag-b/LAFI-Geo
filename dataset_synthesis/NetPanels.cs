using HilbertAligned;
using System.Drawing;
using System.Drawing.Imaging;
using System.Text.RegularExpressions;
namespace HilbertFull;
public record PanelImage(byte[] Png,List<Placement> Placements,List<Placement> ProtectedRegions,object? ReviewAudit=null);
public static class NetPanels
{
    public static PanelImage Render(Scene scene,Dictionary<string,string> names,int width,int height,bool visual,Random rng)
    {
        var netKinds=new[]{"BoxNet","TriNet","PyramidNet","Sector"};
        var netNames=scene.Solids.Where(s=>netKinds.Contains(s.Type)).SelectMany(s=>s.Names).SelectMany(n=>n.Select(c=>c.ToString())).ToHashSet();
        var bodyNames=scene.Points.Select(p=>p.Name).Where(n=>!netNames.Contains(n)).ToHashSet();
        double cut=(scene.Points.Where(p=>netNames.Contains(p.Name)).Max(p=>p.Position.X)+scene.Points.Where(p=>bodyNames.Contains(p.Name)).Min(p=>p.Position.X))/2;
        Scene Subset(bool net)
        {
            var chosen=net?netNames:bodyNames;var s=new Scene();s.Points.AddRange(scene.Points.Where(p=>chosen.Contains(p.Name)));
            s.Strokes.AddRange(scene.Strokes.Where(st=>(st.Points.Average(p=>p.X)<cut)==net));
            s.Marks.AddRange(scene.Marks.Where(m=>(m.At.X<cut)==net));s.Texts.AddRange(scene.Texts.Where(t=>(t.At.X<cut)==net));
            s.Circles.AddRange(scene.Circles.Where(c=>chosen.Contains(c.Name)));s.Solids.AddRange(scene.Solids.Where(x=>x.Names.SelectMany(n=>n.Select(c=>c.ToString())).All(chosen.Contains)));
            s.Planes.AddRange(scene.Planes.Where(p=>p.Vertices.All(c=>chosen.Contains(c.ToString()))));
            s.Measures.AddRange(scene.Measures.Where(m=>Regex.Matches(m.Attribute,@"\b[A-Z]+\b").SelectMany(m=>m.Value.Select(c=>c.ToString())).All(chosen.Contains)));
            return s;
        }
        int panel=(width-60)/2;
        int contentHeight=height-(scene.ReviewNetEdges.Count>0?80:0);
        var left=new Renderer(panel,contentHeight,0,Math.PI/2);var right=new Renderer(panel,contentHeight,scene.ViewYaw,scene.ViewElevation);
        byte[] l=left.Render(Subset(true),names,visual,rng),r=right.Render(Subset(false),names,visual,rng);
        using var bitmap=new Bitmap(width,height);using var g=Graphics.FromImage(bitmap);g.Clear(Color.White);
        using var ls=new MemoryStream(l);using var rs=new MemoryStream(r);using var li=new Bitmap(ls);using var ri=new Bitmap(rs);
        g.DrawImageUnscaled(li,0,0);g.DrawImageUnscaled(ri,panel+60,0);
        using var pen=new Pen(Color.FromArgb(70,90,110),1.6f);g.DrawLine(pen,panel+12,height/2,panel+48,height/2);g.DrawLines(pen,[new(panel+40,height/2-7),new(panel+48,height/2),new(panel+40,height/2+7)]);
        var mappingPlacements=new List<Placement>();
        if(scene.ReviewNetEdges.Count>0)
        {
            using var font=new Font("Times New Roman",20,FontStyle.Regular,GraphicsUnit.Pixel);
            foreach(var (mapping,i) in scene.ReviewNetEdges.Select((e,i)=>(e,i)))
            {
                string text=Scene.Rename(mapping.NetEdge,names)+" ↔ "+Scene.Rename(mapping.SolidEdge,names);
                var size=g.MeasureString(text,font,10000,StringFormat.GenericTypographic);float x=width/2-size.Width/2,y=height-70+i*30;
                g.DrawString(text,font,Brushes.Black,new PointF(x,y),StringFormat.GenericTypographic);mappingPlacements.Add(new("edge_correspondence",text,x,y,size.Width+2,size.Height+2));
            }
        }
        using var ms=new MemoryStream();bitmap.Save(ms,ImageFormat.Png);
        return new(ms.ToArray(),left.Placements.Concat(right.Placements.Select(p=>p with{X=p.X+panel+60})).Concat(mappingPlacements).ToList(),left.ProtectedRegions.Concat(right.ProtectedRegions.Select(p=>p with{X=p.X+panel+60})).ToList(),
            new{panels=new[]{new{panel="net",x=0,bindings=left.DimensionBindings,projection=left.ProjectionAudit},new{panel="solid",x=panel+60,bindings=right.DimensionBindings,projection=right.ProjectionAudit}},coordinate_system="panel-local pixels; add panel x and diagram offset"});
    }
}
