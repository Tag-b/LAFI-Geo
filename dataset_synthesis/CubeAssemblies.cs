using System.Drawing;
using System.Text;
using System.Text.Json;
using HilbertText;
using R = HilbertReviewedV11;

namespace HilbertFull;

/// <summary>Independent synthetic cube inventories; no benchmark image/label input.</summary>
public static class CubeAssemblies
{
    public const string SchemaVersion="taskgeocdl-review-cube-assemblies-6";
    public static readonly string[] Families=["staggered_cube_columns","cube_staircase","terraced_cube_stack"];
    public const string Instruction="Read only this image, including its printed givens. Return exactly construction_cdl, text_cdl, image_cdl as JSON lists. " +
        "For a connected solid stack of congruent cubes with filled vertical columns, use the compact v6 inventory: CubeAssembly(U) and Equal(NumberOfCubes(U),n) in image_cdl, once each. " +
        "U identifies the whole assembly, not a vertex or an extra cube; n is the positive integer number of its component cubes, including occluded cubes in supported columns. " +
        "Use text_cdl: [] when no additional prose conditions remain beyond the assembly type. Do not enumerate the same members again as independent cubes. " +
        "Do not invent hidden rear rows or gaps. This inventory does not specify the full arrangement, contacts or surface area. Never output coordinates, audit data, mass, volume, goals or answers.";
    static readonly JsonSerializerOptions Json=Program.Json;
    public record Cell(int X,int Y,int Z);
    sealed record Face(Cell Cell,string Side,R.V[] Corners);
    static readonly Cell[] Directions=[new(1,0,0),new(-1,0,0),new(0,1,0),new(0,-1,0),new(0,0,1),new(0,0,-1)];
    static Cell Plus(Cell a,Cell b)=>new(a.X+b.X,a.Y+b.Y,a.Z+b.Z);
    static string Hash(object value)=>Program.HashText(JsonSerializer.Serialize(value,Json));

    public static Cell[] Create(string family,Random rng,bool canonical=false)
    {
        var cells=new HashSet<Cell>();
        void Column(int x,int y,int height){for(int z=0;z<height;z++)cells.Add(new(x,y,z));}
        switch(family){
            case "staggered_cube_columns":
                int width=canonical?5:rng.Next(4,8);
                for(int x=0;x<width;x++)Column(x,1,1);
                for(int x=1;x<width-1;x+=2){Column(x,1,canonical?2:rng.Next(2,4));Column(x,0,1);}
                break;
            case "cube_staircase":
                int steps=rng.Next(3,6),depth=rng.Next(1,3);
                for(int x=0;x<steps;x++)for(int y=0;y<depth;y++)Column(x,y,x+1);
                break;
            case "terraced_cube_stack":
                int columns=rng.Next(2,5);
                for(int x=0;x<columns;x++){
                    Column(x,0,rng.Next(1,3));Column(x,1,rng.Next(2,4));
                }
                break;
            default:throw new ArgumentException("Unknown cube assembly family: "+family);
        }
        if(!canonical&&rng.Next(2)==1){int max=cells.Max(c=>c.X);cells=cells.Select(c=>c with{X=max-c.X}).ToHashSet();}
        return cells.OrderBy(c=>c.X).ThenBy(c=>c.Y).ThenBy(c=>c.Z).ToArray();
    }

    static List<Face> Faces(HashSet<Cell> cells)
    {
        var faces=new List<Face>();
        foreach(var c in cells){
            int x=c.X,y=c.Y,z=c.Z;
            if(!cells.Contains(c with{Y=y-1}))faces.Add(new(c,"front",[new(x,y,z),new(x+1,y,z),new(x+1,y,z+1),new(x,y,z+1)]));
            if(!cells.Contains(c with{X=x+1}))faces.Add(new(c,"right",[new(x+1,y,z),new(x+1,y+1,z),new(x+1,y+1,z+1),new(x+1,y,z+1)]));
            if(!cells.Contains(c with{Z=z+1}))faces.Add(new(c,"top",[new(x,y,z+1),new(x+1,y,z+1),new(x+1,y+1,z+1),new(x,y+1,z+1)]));
        }
        return faces;
    }

    static (byte[] Png,object Audit) Render(Cell[] cells,Random rng,int style)
    {
        using var drawing=new R.Drawing();
        drawing.Prose("The solid stack is made of identical cubes. All columns are filled down to the same base.");
        double a=.48+rng.NextDouble()*.34,b=.32+rng.NextDouble()*.24;
        var vertices=cells.SelectMany(c=>from dx in new[]{0,1} from dy in new[]{0,1} from dz in new[]{0,1} select new R.V(c.X+dx,c.Y+dy,c.Z+dz)).ToArray();
        double U(R.V p)=>p.X+a*p.Y;
        double V(R.V p)=>-p.Z-b*p.Y;
        double minU=vertices.Min(U),maxU=vertices.Max(U),minV=vertices.Min(V),maxV=vertices.Max(V);
        double scale=Math.Min(800/(maxU-minU),460/(maxV-minV));
        PointF Project(R.V p)=>new((float)(480+(U(p)-(minU+maxU)/2)*scale),(float)(425+(V(p)-(minV+maxV)/2)*scale));
        double Depth(Face f)=>f.Corners.Average(p=>a*p.X-p.Y+b*p.Z);
        var faces=Faces(cells.ToHashSet()).OrderBy(Depth).ToArray();
        foreach(var face in faces){
            Color colour=(style%3) switch{
                0=>face.Side switch{"front"=>Color.White,"top"=>Color.FromArgb(249,249,249),_=>Color.FromArgb(237,237,237)},
                1=>face.Side switch{"front"=>Color.FromArgb(218,235,247),"top"=>Color.FromArgb(239,248,253),_=>Color.FromArgb(191,216,234)},
                _=>face.Side switch{"front"=>Color.FromArgb(240,225,207),"top"=>Color.FromArgb(253,246,235),_=>Color.FromArgb(218,198,173)}
            };
            drawing.Polygon(face.Corners.Select(Project).ToArray(),colour);
        }
        object audit=new{projection=new{depth_x=a,depth_y=b,scale},
            exterior_face_count=cells.Sum(c=>Directions.Count(d=>!cells.Contains(Plus(c,d)))),
            drawn_faces=faces.Select(f=>new{cell=f.Cell,side=f.Side,screen_corners=f.Corners.Select(Project).ToArray()})};
        return(drawing.Finish(),audit);
    }

    public static void Run(string[] args)
    {
        string Opt(string key,string fallback){int i=Array.IndexOf(args,key);return i<0?fallback:args[i+1];}
        if(!args.Contains("--output"))throw new ArgumentException("--output NEW_DIRECTORY required");
        string root=Path.GetFullPath(Opt("--output",""));
        if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output directory");
        int count=int.Parse(Opt("--count","24")),seed=int.Parse(Opt("--seed","2026102188"));
        if(count<1)throw new ArgumentException("--count must be positive");
        Directory.CreateDirectory(root);
        foreach(string part in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(root,part));
        var sourcePaths=new[]{"TaskGeoCDL/HilbertDatasetV15/CubeAssemblies.cs","evaluate/taskgeocdl_extended_v6/schema.py"};
        Program.Write(Path.Combine(root,"protocol.json"),new{schema_version=SchemaVersion,instruction=Instruction,seed,count,families=Families,
            review_only=true,training_performed=false,integrated_into_frozen_6000=false,
            source_sha256=sourcePaths.ToDictionary(p=>p,p=>Program.Hash(File.ReadAllBytes(p))),
            policy="New synthetic scenes; input is image plus instruction only. Occupancy, count audits and camera are not model inputs. Compact inventory does not encode full boundary topology. Existing v5 releases remain frozen."});
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        using var parser=new StreamWriter(Path.Combine(root,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));
        using var messages=new StreamWriter(Path.Combine(root,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        var keys=new HashSet<string>();
        for(int i=0;i<count;i++){
            string family=Families[i%Families.Length],id=$"cube_review_{i+1:00000}";Cell[] cells=[];string key="";Random rng=new(seed);
            for(int attempt=0;attempt<1000;attempt++){
                rng=new Random(unchecked(seed+i*1009+attempt*9719));cells=Create(family,rng,i==0);key=Hash(cells);
                if(keys.Add(key))break;
                if(attempt==999)throw new InvalidDataException("Unique assembly profiles exhausted");
            }
            var (png,audit)=Render(cells,rng,i);
            var target=new Dictionary<string,string[]>{{"construction_cdl",[]},{"text_cdl",[]},{"image_cdl",["CubeAssembly(U)",$"Equal(NumberOfCubes(U),{cells.Length})"]}};
            string text=JsonSerializer.Serialize(target,Json),ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json";
            File.WriteAllBytes(Path.Combine(root,ip),png);Program.Write(Path.Combine(root,cp),target);
            Program.Write(Path.Combine(root,rp),new{id,family,image_path=ip,cdl_path=cp,schema_version=SchemaVersion,geometry_key=key,
                target_cdl=target,image_sha256=Program.Hash(png),target_sha256=Program.HashText(text),
                component_count_audit_only=cells.Length,occupied_cells_audit_only=cells,render_audit_only=audit,
                model_input="image and frozen instruction only",human_audit_status="pending"});
            manifest.WriteLine(JsonSerializer.Serialize(new{id,family,image_path=ip,cdl_path=cp,record_path=rp,geometry_key=key,image_sha256=Program.Hash(png)},Json));
            parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=Instruction,target_text=text,target_cdl=target},Json));
            messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+Instruction},new{role="assistant",content=text}}},Json));
        }
        Program.Write(Path.Combine(root,"generation_summary.json"),new{count,status="GENERATED_INDEPENDENT_AUDIT_PENDING",schema_version=SchemaVersion});
        Console.WriteLine($"Generated {count} independent cube assembly previews: {root}");
    }
}
