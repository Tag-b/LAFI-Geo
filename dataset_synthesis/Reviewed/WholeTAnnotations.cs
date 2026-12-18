using System.Text.Json;

namespace HilbertReviewedV11;

public sealed record WholeTSpec(Dictionary<string,string[]> Target,Geometry[] Geometry,Quantity[] Quantities,object Audit);

/// <summary>One annotation implementation shared by future C# generation and v11 image-preserving repair.</summary>
public static class WholeTAnnotations
{
    static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower};

    public static WholeTSpec Create(double unit,double depth,bool depthInProse)
    {
        if(unit<=0||depth<=0)throw new ArgumentException("Positive T dimensions required");
        const string front="ABCDEFGH",back="IJKLMNOP";
        (double x,double z)[] profile=[(0,0),(3*unit,0),(3*unit,unit),(2*unit,unit),(2*unit,2*unit),(unit,2*unit),(unit,unit),(0,unit)];
        var points=new Dictionary<string,V>();
        for(int i=0;i<8;i++){
            points[front[i].ToString()]=new(profile[i].x,0,profile[i].z);
            points[back[i].ToString()]=new(profile[i].x,depth,profile[i].z);
        }
        static string Face(string vertices)=>"Shape("+string.Join(',',Enumerable.Range(0,vertices.Length).Select(i=>$"{vertices[i]}{vertices[(i+1)%vertices.Length]}"))+")";
        var construction=new List<string>{Face(front),Face(back),$"Coplanar(U,{front})",$"Coplanar(V,{back})"};
        var image=new List<string>{"Prism(U,V)","PerpendicularBetweenLineAndPlane(BJ,U)","Equal(HeightOfPrism(U,V),LengthOfLine(BJ))"};
        var sideFaces=new List<string>();
        for(int i=0;i<8;i++){
            int j=(i+1)%8;
            string side=$"{front[i]}{front[j]}{back[j]}{back[i]}";
            sideFaces.Add(side);construction.Add(Face(side));image.Add($"Rectangle({side})");
            image.Add($"PerpendicularBetweenLine({front[i]}{front[j]},{front[j]}{front[(j+1)%8]})");
        }
        string[] marked=["BC","CD","DE","EF","FG","GH","HA"];
        foreach(string edge in marked[..^1])image.Add($"Equal(LengthOfLine({edge}),LengthOfLine(AH))");
        image.Add($"Equal(LengthOfLine(AH),{Drawing.F(unit)})");
        var text=new List<string>();
        (depthInProse?text:image).Add($"Equal(HeightOfPrism(U,V),{Drawing.F(depth)})");
        var target=new Dictionary<string,string[]>{{"construction_cdl",construction.ToArray()},{"text_cdl",text.ToArray()},{"image_cdl",image.ToArray()}};
        object audit=new{
            annotation_scope="whole nonconvex T-shaped right prism",
            front_boundary=front,back_boundary=back,side_faces=sideFaces,
            extrusion_vertex_pairs=Enumerable.Range(0,8).Select(i=>$"{front[i]}{back[i]}").ToArray(),
            equal_short_edges=marked,short_edge_anchor="AH",short_edge=unit,extrusion=depth,
            full_front_profile=front.Select(c=>points[c.ToString()]).ToArray(),
            equal_short_edge_markers=marked.Select(edge=>new{edge,from=points[edge[..1]],to=points[edge[1..]],visible_length=unit}).ToArray(),
            concave_vertices=new[]{"D","G"},
            perpendicular_relations="Line perpendicularity, not a false 90-degree polygon interior angle at a concave vertex.",
            source_annotation_comparison="Hilbert #220 uses a basic Cuboid plus a x4 goal. This parser target intentionally describes the complete image using native Shape/Coplanar/Prism conventions, not a literal copy of #220.",
            no_solved_values_in_target=true
        };
        return new(target,[new("PolygonPrism",[front,back,"U","V"],[depth],points)],
            [new("LengthOfLine(AH)",unit,"diagram","front_short_edge"),new("HeightOfPrism(U,V)",depth,depthInProse?"prose":"diagram","extrusion_length")],audit);
    }

    public static void WritePlan(string[] args,string instruction)
    {
        string Opt(string key){int i=Array.IndexOf(args,key);return i<0?throw new ArgumentException(key+" required"):args[i+1];}
        string source=Path.GetFullPath(Opt("--source")),output=Path.GetFullPath(Opt("--plan"));
        if(File.Exists(output))throw new IOException("Preserve existing annotation plan");
        var entries=new List<object>();
        foreach(string line in File.ReadLines(Path.Combine(source,"manifest.jsonl"))){
            using var m=JsonDocument.Parse(line);var row=m.RootElement;
            if(row.GetProperty("family").GetString()!="stepped_prism")continue;
            string record=Path.GetFullPath(Path.Combine(source,row.GetProperty("record_path").GetString()!));
            if(!record.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Record escapes dataset");
            using var r=JsonDocument.Parse(File.ReadAllText(record));var p=r.RootElement.GetProperty("payload");
            if(!p.GetProperty("repair_audit_only").TryGetProperty("t_primitive",out var primitive))continue;
            var sides=primitive.GetProperty("primitive_sides").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
            bool prose=p.GetProperty("quantities_audit_only").EnumerateArray().Any(q=>q.GetProperty("role").GetString()=="basic_block_extrusion"&&q.GetProperty("source").GetString()=="prose");
            var spec=Create(sides[0],sides[2],prose);
            entries.Add(new{id=row.GetProperty("id").GetString(),target_cdl=spec.Target,
                geometry_audit_only=spec.Geometry,quantities_audit_only=spec.Quantities,repair_audit_only=spec.Audit,
                geometry_key=Program.PhysicalKey("stepped_prism",spec.Geometry),source_record_sha256=Hash(File.ReadAllBytes(record))});
        }
        string sourceRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
        var files=Directory.EnumerateFiles(sourceRoot,"*",SearchOption.AllDirectories).Where(p=>new[]{".cs",".csproj",".json",".md",".py",".ps1"}.Contains(Path.GetExtension(p))&&!Path.GetRelativePath(sourceRoot,p).Split(Path.DirectorySeparatorChar).Any(c=>c is "bin" or "obj" or "development"));
        var hashes=files.ToDictionary(p=>Path.GetRelativePath(sourceRoot,p).Replace('\\','/'),p=>Hash(File.ReadAllBytes(p)));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        File.WriteAllText(output,JsonSerializer.Serialize(new{version="whole_t_prism_labels_v12",instruction,entries,source_sha256=hashes,application_sha256=Hash(File.ReadAllBytes(typeof(WholeTAnnotations).Assembly.Location))},Json));
        Console.WriteLine($"C# whole-T annotation plan: {entries.Count} records");
    }

    static string Hash(byte[] value)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(value)).ToLowerInvariant();
}
