using System.Text.RegularExpressions;

namespace HilbertAligned;

// Independent plane windows are drawing aids, never the faces of an implicit solid.
public static class PlaneConfigurations
{
    public static readonly string[] Families=["parallel_planes","perpendicular_planes","intersecting_planes","three_planes","three_parallel_planes","three_perpendicular_planes","three_planes_oblique_cut","four_parallel_planes"];
    public const int VariantCount=8;
    public static bool IsFamily(string family)=>Families.Contains(family);
    public static bool Is(Scene scene)=>scene.Parameters.ContainsKey("plane_configuration");
    public static bool ShowsVertices(Scene scene)=>!Is(scene)||scene.Parameters["plane_vertices_visible"]==1;
    public static string VariantName(int variant)=>new[]{"horizontal","vertical","tilted_left","tilted_right"}[variant/2]+(variant%2==0?"_plane_names_only":"_named_vertices");

    public static Scene Create(string family,Random rng,double yaw,double elevation,int? variant=null)
    {
        if(!IsFamily(family))throw new ArgumentException(family);
        int v=variant??rng.Next(VariantCount);
        if(v<0||v>=VariantCount)throw new ArgumentOutOfRangeException(nameof(variant));
        var s=new Scene{ViewYaw=yaw,ViewElevation=elevation};
        s.Parameters["plane_configuration"]=1;s.Parameters["plane_variant"]=v;
        s.Parameters["plane_vertices_visible"]=v%2;s.Parameters["plane_fill"]=v/2%2==0?1:0;
        double a=9+rng.NextDouble()*5,b=7+rng.NextDouble()*4,h=6+rng.NextDouble()*4;
        s.Parameters["a"]=a;s.Parameters["b"]=b;s.Parameters["h"]=h;
        double turn=(rng.NextDouble()-.5)*.28;
        V Rotate(V p)
        {
            double rx=(v/2) switch{1=>Math.PI/2,2=>.55,3=>-.4,_=>0};
            double ry=(v/2) switch{2=>.45,3=>-.55,_=>0};
            var q=new V(p.X,p.Y*Math.Cos(rx)-p.Z*Math.Sin(rx),p.Y*Math.Sin(rx)+p.Z*Math.Cos(rx));
            var t=new V(q.X*Math.Cos(ry)+q.Z*Math.Sin(ry),q.Y,-q.X*Math.Sin(ry)+q.Z*Math.Cos(ry));
            return new(t.X*Math.Cos(turn)-t.Y*Math.Sin(turn),t.X*Math.Sin(turn)+t.Y*Math.Cos(turn),t.Z);
        }
        void Patch(string name,string vertices,V center,V x,V y)
        {
            V[] corners=[center-x*.5-y*.5,center+x*.5-y*.5,center+x*.5+y*.5,center-x*.5+y*.5];
            for(int i=0;i<4;i++)s.Point(vertices[i].ToString(),Rotate(corners[i]));
            for(int i=0;i<4;i++)s.Edge(vertices[i].ToString(),vertices[(i+1)%4].ToString());
            s.Planes.Add(new(name,vertices));
            // A plane label lies toward a corner, away from the intersection.
            s.Texts.Add(new(name,Rotate(center-x*.29+y*.25),"plane_name"));
            s.Fact($"Plane({name})","visible_name");
            if(ShowsVertices(s)){s.Shape(vertices);s.Construct($"Coplanar({name},{vertices})");}
        }
        void Relation(string kind,string p,string q)=>s.Relation($"{kind}BetweenPlane({p},{q})",$"{p} {(kind=="Parallel"?"∥":"⊥")} {q}",new(0,0,0));
        bool stack=family is "parallel_planes" or "three_parallel_planes" or "four_parallel_planes";
        if(stack)
        {
            int count=family=="four_parallel_planes"?4:family=="three_parallel_planes"?3:2;
            string[] windows=["ABCD","EFGH","IJKL","MNOP"],ids=["U","V","W","X"];
            for(int i=0;i<count;i++)Patch(ids[i],windows[i],new((i-(count-1)*.5)*a*.07,(rng.NextDouble()-.5)*b*.12,i*h*.55),new(a*(1-i*.035),0,0),new(0,b*(1+i*.025),0));
            for(int i=0;i<count;i++)for(int j=i+1;j<count;j++)Relation("Parallel",ids[i],ids[j]);
        }
        else if(family is "perpendicular_planes" or "intersecting_planes")
        {
            double angle=family=="perpendicular_planes"?Math.PI/2:(42+rng.NextDouble()*26)*Math.PI/180;
            Patch("U","ABCD",new(0,0,0),new(a,0,0),new(0,b,0));
            Patch("V","EFGH",new(a*.07,0,0),new(a*1.15,0,0),new(0,h*Math.Cos(angle),h*Math.Sin(angle)));
            s.Line(Rotate(new(-a*.37,0,0)),Rotate(new(a*.44,0,0)));
            if(family=="perpendicular_planes")Relation("Perpendicular","U","V");
        }
        else if(family=="three_perpendicular_planes")
        {
            Patch("U","ABCD",new(0,0,0),new(a,0,0),new(0,b,0));
            Patch("V","EFGH",new(0,0,0),new(a*.9,0,0),new(0,0,h));
            Patch("W","IJKL",new(0,0,0),new(0,b*1.12,0),new(0,0,h*1.14));
            Relation("Perpendicular","U","V");Relation("Perpendicular","U","W");Relation("Perpendicular","V","W");
        }
        else
        {
            Patch("U","ABCD",new(0,0,0),new(a,0,0),new(0,b,0));
            Patch("V","EFGH",new(a*.06,0,h*.62),new(a*.93,0,0),new(0,b*.9,0));
            bool perpendicular=family=="three_planes";
            Patch("W","IJKL",new(0,0,h*.31),new(a*.84,0,0),perpendicular?new(0,0,h*1.6):new(0,b*.8,h*1.6));
            Relation("Parallel","U","V");
            if(perpendicular){Relation("Perpendicular","U","W");Relation("Perpendicular","V","W");}
        }
        Check(s);
        return s;
    }

    static V Cross(V a,V b)=>new(a.Y*b.Z-a.Z*b.Y,a.Z*b.X-a.X*b.Z,a.X*b.Y-a.Y*b.X);
    static double Dot(V a,V b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    public static void Check(Scene s)
    {
        if(!Is(s))return;
        if(s.Solids.Count!=0||s.Measures.Count!=0||s.Marks.Count!=0)throw new InvalidDataException("Independent planes acquired a solid, length or angle");
        var normals=new Dictionary<string,V>();
        foreach(var p in s.Planes)
        {
            var q=p.Vertices.Select(c=>s.P(c.ToString())).ToArray();
            if(q.Length!=4||p.Vertices.Distinct().Count()!=4)throw new InvalidDataException("Invalid plane window vertices");
            var n=Cross(q[1]-q[0],q[3]-q[0]);
            if(n.Norm<1e-8||Math.Abs(Dot(n,q[2]-q[0]))>n.Norm*1e-7)throw new InvalidDataException("Nonplanar window");
            normals[p.Name]=n*(1/n.Norm);
        }
        var actual=s.Clauses.Where(c=>c.Section!="construction_cdl").Select(c=>c.Text).ToHashSet();
        if(actual.Count!=s.Clauses.Count(c=>c.Section!="construction_cdl"))throw new InvalidDataException("Duplicate plane fact");
        var expected=s.Planes.Select(p=>$"Plane({p.Name})").ToHashSet();
        for(int i=0;i<s.Planes.Count;i++)for(int j=i+1;j<s.Planes.Count;j++)
        {
            string p=s.Planes[i].Name,q=s.Planes[j].Name;double dot=Math.Abs(Dot(normals[p],normals[q]));
            if(dot>1-1e-8)expected.Add($"ParallelBetweenPlane({p},{q})");
            else if(dot<1e-8)expected.Add($"PerpendicularBetweenPlane({p},{q})");
        }
        if(!actual.SetEquals(expected))throw new InvalidDataException("Plane relations disagree with physical normals or plane count");
        foreach(var c in s.Clauses.Where(c=>c.Evidence=="visible_relation_symbol"))
        {
            var a=Regex.Match(c.Text,@"^(Parallel|Perpendicular)BetweenPlane\(([A-Z]),([A-Z])\)$");
            string glyph=$"{a.Groups[2]} {(a.Groups[1].Value=="Parallel"?"∥":"⊥")} {a.Groups[3]}";
            if(!a.Success||!s.Texts.Any(t=>t.Kind=="relation_symbol"&&t.Text==glyph))throw new InvalidDataException("Unsupported plane relation");
        }
        if(!ShowsVertices(s)&&s.Clauses.Any(c=>c.Section=="construction_cdl"))throw new InvalidDataException("Unprinted window corners leaked into CDL");
    }
}
