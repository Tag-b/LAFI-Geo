using System.Globalization;
using System.Text.Json;

namespace HilbertReviewedV11;

public sealed record DatasetDrawing(byte[] Png,Dictionary<string,string[]> Target,string GeometryKey,object Payload,object Diversity);

public static partial class Program
{
    public static readonly HashSet<string> DatasetFamilies=["cylinder","cone","cube","square_pyramid","three_cylinders","hollow_pipe","stepped_prism","partial_cylinder","sector","polygon_area","similar_spheres","spherical_cavity"];

    public static string PhysicalKey(string family,IEnumerable<Geometry> geometry)=>Hash(System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new{family,geometry=geometry.Select(g=>new{g.Kind,g.Names,g.Parameters,g.Points})},Json)));

    public static HashSet<string> ReviewedPhysicalKeys(string reviewRoot)
    {
        var keys=new HashSet<string>();
        foreach(string line in File.ReadLines(Path.Combine(reviewRoot,"manifest.jsonl"))){
            using var m=JsonDocument.Parse(line);using var r=JsonDocument.Parse(File.ReadAllText(Path.Combine(reviewRoot,m.RootElement.GetProperty("record_path").GetString()!)));
            string family=m.RootElement.GetProperty("family").GetString()!;if(family=="cylinder_height")family="cylinder";
            var geometry=JsonSerializer.Deserialize<Geometry[]>(r.RootElement.GetProperty("geometry_audit_only").GetRawText(),Json)!;
            if(DatasetFamilies.Contains(family))keys.Add(PhysicalKey(family,geometry));
        }
        return keys;
    }

    public static DatasetDrawing CreateDatasetDrawing(string family,Random rng,bool language,bool visual,HashSet<string> excluded)
    {
        using var s=new Sample();int variant=rng.Next(2),style=rng.Next(3),k=0;
        double Step(double lo,double hi,double step=.5)=>rng.Next((int)Math.Ceiling(lo/step),(int)Math.Floor(hi/step)+1)*step;
        void Set(string key,double value)=>s.Parameters[key]=value;
        switch(family){
            case "hollow_pipe":
                double outer=Step(6,12),inner=Step(outer*.35,outer*.65);Set("outer",outer);Set("inner",inner);Set("height",Step(outer*.85,outer*1.65));
                Pipe(s,variant,rng.Next(4),language);break;
            case "cone":
                // Keep exact 3:4:5 / 5:12:13 dimensions while providing enough
                // distinct physical instances for every split after deduplication.
                bool tall=rng.Next(2)==0;Set("t",Step(.5,6,.01));Set("cone_r",tall?5:3);Set("cone_h",tall?12:4);
                Cone(s,variant,0,language);break;
            case "square_pyramid":
                bool high=rng.Next(2)==0;Set("t",Step(.5,5,.01));Set("pyramid_a",high?10:6);Set("pyramid_h",high?12:4);
                Pyramid(s,variant,0,language);break;
            case "three_cylinders":
                Set("r0",Step(4,5.5));Set("r1",Step(2.5,3));Set("r2",Step(5,6.5));
                Set("h0",Step(2,3.5));Set("h1",Step(5,6.5));Set("h2",Step(2,3.5));
                ThreeCylinders(s,variant,style);break;
            case "cube":
                Set("side",Step(3,25,.05));Set("pixels",Step(190,320,.5));EmptyCube(s,variant,0);break;
            case "cylinder":
                double h=Step(7,22,.1);Set("height",h);Set("radius",Step(h*.28,h*.43,.05));CylinderHeight(s,variant);break;
            case "partial_cylinder":
                k=rng.Next(2);double r=Step(4,8,.05);Set("radius",r);Set("height",Step(r*1.5,r*2.1,.05));
                PartialCylinder(s,variant,k,language);break;
            case "sector":
                Set("radius",Step(3,24,.05));Sector(s,variant,language);break;
            case "stepped_prism":
                double unit=Step(3,24,1.5);Set("short_edge",unit);Set("depth",Step(unit*1.2,unit*2,.5));Stepped(s,variant);break;
            case "polygon_area":
                k=rng.Next(4);Set("area",Step(20,65,.5));Set("depth",Step(4,12,.5));PolygonArea(s,variant,k);break;
            case "similar_spheres":
                double small=Step(2,6,.25);Set("sphere_r0",small);Set("sphere_r1",Step(small*1.5,small*2.5,.25));
                variant=language?0:1;SimilarSpheres(s,variant);break;
            case "spherical_cavity":
                if(!language)throw new InvalidDataException("Cavity subtraction needs the printed given");
                Set("side",Step(6,24,.1));Cavity(s,variant);break;
            default:throw new ArgumentException(family);
        }
        if(language&&s.Prose.Length==0)PromoteGiven(s,family);
        if(!language&&(s.Prose.Length!=0||s.Target["text_cdl"].Count!=0))throw new InvalidDataException("Unexpected prose in diagram-only sample");
        string key=PhysicalKey(family,s.Geometry);
        if(excluded.Contains(key))throw new InvalidDataException("duplicate_or_reviewed_v11_geometry");
        if(s.Prose.Length>0)s.D.Prose(s.Prose);
        byte[] png=s.D.Finish();
        var target=s.Target.ToDictionary(x=>x.Key,x=>x.Value.ToArray());
        object payload=new{schema="reviewed_v11",family,prose=s.Prose,geometry_audit_only=s.Geometry,quantities_audit_only=s.Quantities,label_boxes_audit_only=s.D.Labels,repair_audit_only=s.RepairAudit,goal_cdl_for_review_only=s.GoalForReviewOnly,source_recipe="reviewed_v11_parameterised",has_point_names=false,model_input="image plus one frozen instruction only"};
        object diversity=new{style="canonical_unlabeled",annotation_variant=variant,dimension_style=style,parameter_set=key,parameters=s.Parameters,visual_policy=visual?"independently sampled shapes; reviewed drawing style retained":"reviewed drawing style",profile="reviewed_v11"};
        return new(png,target,key,payload,diversity);
    }

    static void PromoteGiven(Sample s,string family)
    {
        var q=s.Quantities.FirstOrDefault(x=>x.Source=="diagram"&&(x.Role.Contains("height")||x.Role.Contains("extrusion")))??s.Quantities.FirstOrDefault(x=>x.Source=="diagram");
        if(q is null){
            if(family!="cube")throw new InvalidDataException("No visible given available for a prose slot");
            s.Target["image_cdl"].Remove("Cube(ABCDEFGH)");s.F("Cube(ABCDEFGH)","text_cdl");s.Prose="The solid is a cube.";return;
        }
        string subject=q.Role switch{
            "axis_height"=>"cylinder height","cube_side"=>"cube side length","extrusion_length" or "basic_block_extrusion"=>"depth of the prism",
            "front_short_edge" or "basic_block_short_edge"=>"marked short edge length","front_width"=>"overall front width","front_polygon_area"=>"area of the front polygon",
            "sphere_radius"=>"radius of the sphere",_=>q.Role.StartsWith("cylinder_")?"height of the "+new[]{"bottom","middle","top"}[int.Parse(q.Role.Split('_')[1])]+" cylinder":throw new InvalidDataException("Unknown prose role "+q.Role)};
        string clause=$"Equal({q.Attribute},{Drawing.F(q.Value)})";
        s.Target["image_cdl"].Remove(clause);s.F(clause,"text_cdl");s.Quantities[s.Quantities.IndexOf(q)]=q with{Source="prose"};
        s.Prose=$"The {subject} is {Drawing.F(q.Value)} {(q.Role=="front_polygon_area"?"square centimetres":"cm")}.";
    }
}
