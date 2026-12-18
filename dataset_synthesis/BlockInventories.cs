using System.Drawing;
using System.Text;
using System.Text.Json;
using R=HilbertReviewedV11;
namespace HilbertFull;

public static class BlockInventories
{
    public static readonly string[] Families=["cube_assembly","mixed_block_assembly"];
    public record Block(int X,int Y,int Z,int Width,int Depth,int Height);
    static bool Cube(Block b)=>b.Width==b.Depth&&b.Depth==b.Height;
    public static R.DatasetDrawing CreateForFull(string family,Random rng,bool language,bool visual)
    {
        if(!language)throw new InvalidDataException("Inventory needs visible identical-cube/component conditions");
        Block[] blocks;
        if(family=="cube_assembly"){
            string recipe=CubeAssemblies.Families[rng.Next(CubeAssemblies.Families.Length)];
            blocks=CubeAssemblies.Create(recipe,rng).Select(c=>new Block(c.X,c.Y,c.Z,1,1,1)).ToArray();
        }else{
            int width=rng.Next(3,9),height=rng.Next(2,8),depth=rng.Next(1,4);if(width-1==depth&&depth==height)height++;
            var parts=new List<Block>{new(0,0,0,width,depth,1),new(1,0,1,width-1,depth,height)};
            // Small cubes are one physical unit on each axis; vary depth by
            // repeating actual cubes, not by stretching them into cuboids.
            for(int y=0;y<depth;y++){
                for(int z=1;z<=height;z++)parts.Add(new(0,y,z,1,1,1));
                for(int x=0;x<width;x++)parts.Add(new(x,y,height+1,1,1,1));
            }
            blocks=parts.ToArray();
        }
        using var d=new R.Drawing();
        d.Prose(family=="cube_assembly"?"All small cubes are identical. Every vertical column is filled down to the same base.":"All small cubes are identical. Each larger rectangular block is one component; the seams separate components. Every vertical column is filled to the base.");
        var occupied=new HashSet<(int,int,int)>();
        foreach(var b in blocks)for(int x=b.X;x<b.X+b.Width;x++)for(int y=b.Y;y<b.Y+b.Depth;y++)for(int z=b.Z;z<b.Z+b.Height;z++)if(!occupied.Add((x,y,z)))throw new InvalidDataException("Overlapping inventory blocks");
        double ax=.5+rng.NextDouble()*.35,az=.28+rng.NextDouble()*.24;
        var vertices=blocks.SelectMany(b=>from dx in new[]{0,b.Width} from dy in new[]{0,b.Depth} from dz in new[]{0,b.Height} select new R.V(b.X+dx,b.Y+dy,b.Z+dz)).ToArray();
        double U(R.V p)=>p.X+ax*p.Y;double V(R.V p)=>-p.Z-az*p.Y;
        double minX=vertices.Min(U),maxX=vertices.Max(U),minY=vertices.Min(V),maxY=vertices.Max(V),sc=Math.Min(760/(maxX-minX),470/(maxY-minY));
        PointF Q(R.V p)=>new((float)(480+(U(p)-(minX+maxX)/2)*sc),(float)(425+(V(p)-(minY+maxY)/2)*sc));
        var faces=new List<(R.V[] Points,string Side)>();
        foreach(var b in blocks){
            int x=b.X,y=b.Y,z=b.Z,w=b.Width,h=b.Height,depth=b.Depth;
            bool frontCovered=Enumerable.Range(x,w).All(xx=>Enumerable.Range(z,h).All(zz=>occupied.Contains((xx,y-1,zz))));
            bool rightCovered=Enumerable.Range(y,depth).All(yy=>Enumerable.Range(z,h).All(zz=>occupied.Contains((x+w,yy,zz))));
            bool topCovered=Enumerable.Range(x,w).All(xx=>Enumerable.Range(y,depth).All(yy=>occupied.Contains((xx,yy,z+h))));
            if(!frontCovered)faces.Add(([new(x,y,z),new(x+w,y,z),new(x+w,y,z+h),new(x,y,z+h)],"front"));
            if(!rightCovered)faces.Add(([new(x+w,y,z),new(x+w,y+depth,z),new(x+w,y+depth,z+h),new(x+w,y,z+h)],"right"));
            if(!topCovered)faces.Add(([new(x,y,z+h),new(x+w,y,z+h),new(x+w,y+depth,z+h),new(x,y+depth,z+h)],"top"));
        }
        foreach(var f in faces.OrderBy(f=>f.Points.Average(p=>ax*p.X-p.Y+az*p.Z)))d.Polygon(f.Points.Select(Q).ToArray(),f.Side=="front"?Color.White:f.Side=="top"?Color.FromArgb(243,248,253):Color.FromArgb(214,229,240));
        int cubes=blocks.Count(Cube),cuboids=blocks.Length-cubes;
        var target=new Dictionary<string,string[]>{{"construction_cdl",[]},{"text_cdl",[]},{"image_cdl",family=="cube_assembly"?["CubeAssembly(U)",$"Equal(NumberOfCubes(U),{cubes})"]:["BlockAssembly(U)",$"Equal(NumberOfCubes(U),{cubes})",$"Equal(NumberOfCuboids(U),{cuboids})"]}};
        string profile=JsonSerializer.Serialize(blocks.OrderBy(b=>b.X).ThenBy(b=>b.Y).ThenBy(b=>b.Z),HilbertText.Program.Json),key=HilbertText.Program.HashText(family+":"+profile);
        object payload=new{schema="block_inventory_v16",family,prose=family=="cube_assembly"?"identical cubes, filled columns":"identical cubes and indivisible larger rectangular blocks",blocks_audit_only=blocks,physical_profile=profile,label_boxes_audit_only=d.Labels,expected_inventory_audit_only=new{cubes,cuboids},representation_scope="Component inventory only; full contact topology and surface area are not encoded",source_policy="New procedural blocks, no benchmark image or gold label input"};
        return new(d.Finish(),target,key,payload,new{profile="block_inventory_v16",physical_parameter_set=key});
    }
    public static void Run(string[] args)
    {
        string Opt(string k,string d){int i=Array.IndexOf(args,k);return i<0?d:args[i+1];}
        string root=Path.GetFullPath(Opt("--output","TaskGeoCDL/block_inventory_review_20261021_v1"));if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output");
        int per=int.Parse(Opt("--per-family","20")),seed=int.Parse(Opt("--seed","2026102195"));if(per<1)throw new ArgumentException("Positive per-family count required");
        Directory.CreateDirectory(root);foreach(string part in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(root,part));
        var source=new[]{"TaskGeoCDL/HilbertDatasetV15/BlockInventories.cs","TaskGeoCDL/HilbertDatasetV15/CubeAssemblies.cs","evaluate/taskgeocdl_extended_v8/schema.py"};
        HilbertText.Program.Write(Path.Combine(root,"protocol.json"),new{schema_version=RepairContract.SchemaVersion,instruction=DatasetV15Policy.Instruction,families=Families,per_family=per,source_sha256=source.ToDictionary(p=>p,p=>HilbertText.Program.Hash(File.ReadAllBytes(p))),training_performed=false});
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));using var parser=new StreamWriter(Path.Combine(root,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));using var messages=new StreamWriter(Path.Combine(root,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        var profiles=new HashSet<string>();int index=0;
        foreach(string family in Families)for(int i=0;i<per;i++){
            R.DatasetDrawing? drawing=null;
            for(int attempt=0;attempt<1000;attempt++){
                drawing=CreateForFull(family,new Random(unchecked(seed+index*1009+attempt*9719)),true,false);if(profiles.Add(drawing.GeometryKey))break;drawing=null;
            }
            if(drawing is null)throw new InvalidDataException("Inventory profiles exhausted");
            string id=$"inventory_completion_{++index:00000}",ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json",ih=HilbertText.Program.Hash(drawing.Png),text=JsonSerializer.Serialize(drawing.Target,HilbertText.Program.Json);
            File.WriteAllBytes(Path.Combine(root,ip),drawing.Png);HilbertText.Program.Write(Path.Combine(root,cp),drawing.Target);HilbertText.Program.Write(Path.Combine(root,rp),new{id,family,image_path=ip,cdl_path=cp,target_cdl=drawing.Target,image_sha256=ih,target_sha256=HilbertText.Program.HashText(text),payload=drawing.Payload});
            manifest.WriteLine(JsonSerializer.Serialize(new{id,family,image_path=ip,cdl_path=cp,record_path=rp,image_sha256=ih},HilbertText.Program.Json));
            parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=DatasetV15Policy.Instruction,target_text=text,target_cdl=drawing.Target},HilbertText.Program.Json));
            messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+DatasetV15Policy.Instruction},new{role="assistant",content=text}}},HilbertText.Program.Json));
        }
        HilbertText.Program.Write(Path.Combine(root,"generation_summary.json"),new{count=index,status="GENERATED_AUDIT_PENDING"});Console.WriteLine($"Generated {index} cube/mixed inventory samples");
    }
}
