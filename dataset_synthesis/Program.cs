using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using HilbertAligned;

namespace HilbertText;

public record ProseLine(string Kind,int Paragraph,string Text,float X,float Y,float Width,float Height);
public record CompositeImage(byte[] Png,int Width,int Height,int DiagramX,int DiagramY,int DiagramWidth,int DiagramHeight,List<ProseLine> ProseLines,List<Placement> Placements,List<Placement> ProtectedRegions,OrthographicImage? Orthographic,object? ReviewAudit=null);

public static class Program
{
    public static readonly JsonSerializerOptions Json=new(){PropertyNamingPolicy=JsonNamingPolicy.SnakeCaseLower,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    public static readonly Family[] Catalog=Templates.Catalog.Concat(ThreeViews.Catalog).ToArray();
    public const string Instruction="Read this geometry image, including any printed problem text. Return exactly construction_cdl, text_cdl, image_cdl using Hilbert predicates. Put explicit given prose conditions in text_cdl; return text_cdl: [] when none are stated. Put diagram facts in image_cdl. Question requests are not given conditions. Preserve visible names, numbers and expressions; do not solve or output goals, answers, coordinates or explanations. For unlabeled orthographic views use canonical entities: a cylinder or cone has base centre O and top centre/apex P; a cuboid has bottom ABCD and top EFGH; a triangular prism has bottom ABC and top DEF; a stacked cylinder/cone uses Cylinder(O,P) and Cone(P,Q). For these views A is front-left, B front-right, remaining base vertices follow the top-view boundary; U,V denote bottom/top planes. Print dimensions as shown, including diameter rather than a calculated radius.";
    public static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    public static string HashText(string s)=>Hash(Encoding.UTF8.GetBytes(s));
    public static void Write(string path,object value)=>File.WriteAllText(path,JsonSerializer.Serialize(value,Json),new UTF8Encoding(false));
    public static Dictionary<string,string[]> Target(Scene s,Dictionary<string,string> names)=>HilbertFull.RepairContract.StandalonePartialSolids(HilbertFull.RepairContract.StandaloneHemispheres(new[]{"construction_cdl","text_cdl","image_cdl"}.ToDictionary(k=>k,k=>s.Clauses.Where(c=>c.Section==k).Select(c=>Scene.Rename(c.Text,names)).Distinct().ToArray())));
    public static void Main(string[] args)
    {
        CultureInfo.CurrentCulture=CultureInfo.InvariantCulture;
        string Option(string key,string fallback){int k=Array.IndexOf(args,key);return k<0?fallback:args[k+1];}
        if(args.Contains("--self-test")){SelfTest();return;}
        if(!args.Contains("--output"))throw new ArgumentException("--output NEW_DIRECTORY is required");
        string output=Path.GetFullPath(Option("--output",""));
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Refusing a nonempty output directory");
        bool smoke=args.Contains("--smoke");int seed=int.Parse(Option("--seed","2026101604"));
        var excludedPaths=Enumerable.Range(0,args.Length).Where(i=>args[i]=="--exclude-manifest").Select(i=>Path.GetFullPath(args[i+1])).ToArray();
        var excluded=new HashSet<string>();
        foreach(string excludedPath in excludedPaths)
            foreach(string line in File.ReadLines(excludedPath)){using var d=JsonDocument.Parse(line);excluded.Add(d.RootElement.GetProperty("geometry_key").GetString()!);}
        string sourceRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
        var sourceHashes=Directory.EnumerateFiles(sourceRoot,"*",SearchOption.AllDirectories)
            .Where(p=>new[]{".cs",".csproj",".py"}.Contains(Path.GetExtension(p))&&!p.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar)&&!p.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar))
            .ToDictionary(p=>Path.GetRelativePath(sourceRoot,p).Replace('\\','/'),p=>Hash(File.ReadAllBytes(p)));
        Directory.CreateDirectory(output);Directory.CreateDirectory(Path.Combine(output,"exports"));
        var splits=smoke?new[]{("preview",Catalog.Length*4)}:new[]{("train",4000),("validation",500),("iid_test",500),("composition_test",500),("visual_test",500)};
        Write(Path.Combine(output,"protocol.json"),new{
            name="HilbertMulti-CSharp-6K-v3",seed,smoke,smoke_sample_count=Catalog.Length*4,instruction=Instruction,
            generation_language="C# / System.Drawing",input="one image; optional given prose and optional question request; either a solid diagram or three aligned orthographic views",
            target="construction_cdl + text_cdl + image_cdl",text_cdl_policy="964 empty, 1735 single-condition, 3301 multi-condition (2-5 clauses); approximate source 205/369/702 of 1276 for these three categories. Each explicit prose condition has its own CDL and evidence binding.",
            empty_text_counts=new Dictionary<string,int>{{"train",643},{"validation",80},{"iid_test",80},{"composition_test",80},{"visual_test",81}},
            single_text_counts=new Dictionary<string,int>{{"train",1157},{"validation",145},{"iid_test",145},{"composition_test",145},{"visual_test",143}},
            multi_condition_policy="Dimensions plus solid types, shapes, spatial relations, centres, midpoint/diameter/altitude and existing area/volume/affine givens. Added numeric/relation conditions can retain visible evidence or move fully to prose. No duplicate clauses, no answer inference; maximum 5 explicit facts.",
            orthographic_policy="Five families. About 80% have no given prose, with canonical entity names specified in the input instruction. Labels retain printed diameter, not inferred radius. Projection and world geometry are stored only for audit.",
            image_cdl_policy="Solid diagram conventions, visible marks and printed diagram quantities only; moved prose dimensions are removed from diagram numeric labels",
            expression_policy="Numeric, x, arithmetic affine expressions, equality of lengths; known area/volume may be stated explicitly in prose. Source role is preserved.",
            numerical_policy="Printed decimal measurements and coefficients rounded to 4 places; parser reproduces printed expressions, never evaluates them",
            split_policy="4000 train; 500 validation; 500 iid_test; 500 heldout four composition layouts; 500 visual_test changes solid camera and rendering. Numeric prose uses heldout formulations; fixed geometric declarations are shared across splits. Orthographic views stay orthographic.",
            catalog=Catalog,application_sha256=Hash(File.ReadAllBytes(typeof(Program).Assembly.Location)),source_sha256=sourceHashes,
            author_gdl_revision="6e10b25b015ed46d4258e0d4bbb8c6b23a9a23d4",source_release="WendingGao/Hilbert-Geo2K@5141ff601b32fbf987094b76ade0d921b75c9756",
            excluded_geometry_manifests=excludedPaths.Select(p=>new{path=p,sha256=Hash(File.ReadAllBytes(p))}),
            questions="Contextual request sentences are rendered but not parser targets; no goal/answer supervision or solver-validation claim",
            human_audit="not_performed",training_performed=false,coverage="45 template families; five new three-view families; predicate vocabulary coverage is not full Hilbert case coverage"
        });
        var usedGeometry=new HashSet<string>();var usedImages=new HashSet<string>();var counts=new Dictionary<string,int>();var modes=new Dictionary<string,int>();var rejects=new Dictionary<string,int>();int global=0;
        using var manifest=new StreamWriter(Path.Combine(output,"manifest.jsonl"),false,new UTF8Encoding(false));
        foreach(var (split,n) in splits)
        {
            foreach(string dir in new[]{"images","cdl","records"})Directory.CreateDirectory(Path.Combine(output,split,dir));
            var families=Catalog.Where(f=>smoke||(split=="composition_test")==f.CompositionOnly).ToArray();
            var emptySchedule=EmptySchedule(families,n,split,unchecked(seed+global));
            var conditionSchedule=ConditionSchedule(families,n,split,emptySchedule,unchecked(seed+global+271));
            using var parser=new StreamWriter(Path.Combine(output,"exports",split+".parser.jsonl"),false,new UTF8Encoding(false));
            using var messages=new StreamWriter(Path.Combine(output,"exports",split+".messages.jsonl"),false,new UTF8Encoding(false));
            for(int i=0;i<n;i++)
            {
                var family=families[i%families.Length];bool accepted=false;
                for(int attempt=0;attempt<500&&!accepted;attempt++)
                {
                    int sampleSeed=unchecked(seed+global*1009+attempt*9176);var rng=new Random(sampleSeed);bool visual=split=="visual_test";
                    double yaw=(visual?rng.Next(-65,-48):rng.Next(-39,-24))*Math.PI/180,elevation=(visual?rng.Next(38,44):rng.Next(19,30))*Math.PI/180;
                    bool orthographic=ThreeViews.IsFamily(family.Id);
                    var scene=orthographic?ThreeViews.Create(family.Id,rng):Templates.Create(family.Id,rng,yaw,elevation);
                    string geometryKey=HashText(JsonSerializer.Serialize(new{points=scene.Points,solids=scene.Solids},Json));
                    if(usedGeometry.Contains(geometryKey)||excluded.Contains(geometryKey)){Reject("duplicate_or_excluded_geometry");continue;}
                    TextExample example;
                    try{example=MultipleConditions.Expand(TextConditions.Apply(scene,rng,visual,emptySchedule.Contains(i)),conditionSchedule[i],rng,visual);}
                    catch(InvalidDataException){Reject("insufficient_condition_candidates");continue;}
                    TextConditions.RebindEvidence(scene);var names=orthographic?ThreeViews.Names(family.Id):scene.Names(rng);
                    var target=Target(scene,names);if(target["text_cdl"].Length!=conditionSchedule[i])throw new InvalidDataException("Incorrect text condition count");
                    string[] given=example.GivenProse.Select(p=>Scene.Rename(p,names)).ToArray();string question=Scene.Rename(example.Request,names);
                    CompositeImage composite;
                    try{composite=Draw(example,names,given,question,visual,rng,yaw,elevation,family.Id);}
                    catch(InvalidDataException){Reject("text_layout");continue;}
                    string imageHash=Hash(composite.Png);if(usedImages.Contains(imageHash)){Reject("identical_image");continue;}
                    string id=$"hgc_{split}_{i+1:00000}",imagePath=$"{split}/images/{id}.png",cdlPath=$"{split}/cdl/{id}.json",recordPath=$"{split}/records/{id}.json";
                    string targetText=JsonSerializer.Serialize(target,Json);
                    File.WriteAllBytes(Path.Combine(output,imagePath),composite.Png);Write(Path.Combine(output,cdlPath),target);
                    Write(Path.Combine(output,recordPath),new{
                        id,split,family=family.Id,group=family.Group,condition_mode=example.Mode,image_path=imagePath,cdl_path=cdlPath,sample_seed=sampleSeed,
                        geometry_key=geometryKey,image_sha256=imageHash,target_sha256=HashText(targetText),target_cdl=target,canonical_cdl=Target(scene,new()),name_map=names,
                        embedded_prose=given,canonical_given_prose=example.GivenProse,question_request=question,canonical_question_request=example.Request,
                        text_condition_count=conditionSchedule[i],base_condition_mode=example.BaseMode,additional_given_audit=example.AdditionalGivens,
                        input_representation=orthographic?"three_orthographic_views":"solid_diagram",entity_naming_policy=orthographic?"canonical_virtual_entities_from_instruction":"visible_point_names",
                        image_width=composite.Width,image_height=composite.Height,diagram_rect=new{x=composite.DiagramX,y=composite.DiagramY,width=composite.DiagramWidth,height=composite.DiagramHeight},
                        camera=new{yaw,elevation},prose_font_px=visual?26:24,diagram_font_px=visual?21:20,
                        prose_placements=composite.ProseLines,
                        text_placements=composite.Placements.Select(p=>p with{X=p.X+composite.DiagramX,Y=p.Y+composite.DiagramY}),
                        protected_regions=composite.ProtectedRegions.Select(p=>p with{X=p.X+composite.DiagramX,Y=p.Y+composite.DiagramY}),
                        orthographic_projection_for_audit_only=composite.Orthographic is null?null:new{panels=composite.Orthographic.Panels,strokes=composite.Orthographic.Strokes,dimensions=composite.Orthographic.Dimensions},
                        coordinates_for_audit_only=scene.Points,solids_for_audit_only=scene.Solids,planes_for_audit_only=scene.Planes,circles_for_audit_only=scene.Circles,
                        measures_for_audit_only=scene.Measures,marks_for_audit_only=scene.Marks,diagram_free_text_for_audit_only=scene.Texts,clause_evidence=scene.Clauses,
                        variable_values_for_audit_only=example.Variables,quantity_expressions_for_audit_only=example.QuantityExpressions,
                        human_audit_status="not_reviewed",goal_answer_in_training_target=false
                    });
                    var row=new{id,split,family=family.Id,condition_mode=example.Mode,text_condition_count=conditionSchedule[i],input_representation=orthographic?"three_orthographic_views":"solid_diagram",has_text_conditions=given.Length>0,image_path=imagePath,cdl_path=cdlPath,record_path=recordPath,geometry_key=geometryKey,image_sha256=imageHash};
                    manifest.WriteLine(JsonSerializer.Serialize(row,Json));
                    parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=imagePath,instruction=Instruction,target_text=targetText,target_cdl=target},Json));
                    messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{imagePath},messages=new[]{new{role="user",content="<image>\n"+Instruction},new{role="assistant",content=targetText}}},Json));
                    usedGeometry.Add(geometryKey);usedImages.Add(imageHash);counts[family.Id]=counts.GetValueOrDefault(family.Id)+1;modes[example.Mode]=modes.GetValueOrDefault(example.Mode)+1;accepted=true;global++;
                }
                if(!accepted)throw new InvalidDataException("Exhausted attempts: "+family.Id);
            }
            Console.WriteLine($"Completed {split}: {n}");
        }
        manifest.Flush();manifest.Dispose();
        Write(Path.Combine(output,"generation_summary.json"),new{count=global,family_counts=counts,condition_modes=modes,rejects,manifest_sha256=Hash(File.ReadAllBytes(Path.Combine(output,"manifest.jsonl"))),status="GENERATED_VALIDATION_PENDING"});
        Console.WriteLine($"Generated {global} text+diagram images at {output}");
        void Reject(string k)=>rejects[k]=rejects.GetValueOrDefault(k)+1;
    }
    public static CompositeImage Draw(TextExample example,Dictionary<string,string> names,string[] given,string question,bool visual,Random rng,double yaw,double elevation,string family)
    {
        bool orthographic=ThreeViews.IsFamily(family);
        bool netPanels=family.EndsWith("_net");
        int width=netPanels?1600:orthographic?880:example.Scene.Points.Count>=12?1200:1000,diagramWidth=width-80,diagramHeight=netPanels?800:orthographic?640:example.Scene.Points.Count>=12?820:720;float fontSize=visual?26:24;
        using var font=new Font(visual?"Cambria":"Times New Roman",fontSize,FontStyle.Regular,GraphicsUnit.Pixel);
        using var probe=new Bitmap(width,1);using var measuring=Graphics.FromImage(probe);var lines=new List<ProseLine>();float y=22;
        for(int p=0;p<given.Length+1;p++)
        {
            string paragraph=p<given.Length?given[p]:question;
            foreach(string line in Wrap(measuring,font,paragraph,width-60))
            {
                var size=measuring.MeasureString(line,font,new PointF(),StringFormat.GenericTypographic);
                lines.Add(new(p<given.Length?"given_prose":"question_request",p,line,28,y,size.Width+2,size.Height+2));y+=fontSize+9;
            }
        }
        int top=lines.Count==0?20:Math.Max(120,(int)Math.Ceiling((y+18)/20)*20);if(top>420)throw new InvalidDataException("Prose too tall");
        int height=top+diagramHeight+20;var renderer=new Renderer(diagramWidth,diagramHeight,yaw,elevation);
        OrthographicImage? three=orthographic?ThreeViews.Render(example.Scene,family,diagramWidth,diagramHeight,visual):null;
        var panels=netPanels?HilbertFull.NetPanels.Render(example.Scene,names,diagramWidth,diagramHeight,visual,rng):null;
        byte[] image=panels?.Png??three?.Png??renderer.Render(example.Scene,names,visual,rng);
        using var stream=new MemoryStream(image);using var diagram=new Bitmap(stream);using var bitmap=new Bitmap(width,height);using var g=Graphics.FromImage(bitmap);
        g.Clear(Color.White);g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var brush=new SolidBrush(Color.FromArgb(30,36,44));
        foreach(var line in lines)g.DrawString(line.Text,font,brush,new PointF(line.X,line.Y),StringFormat.GenericTypographic);
        g.DrawImageUnscaled(diagram,40,top);using var output=new MemoryStream();bitmap.Save(output,ImageFormat.Png);
        return new(output.ToArray(),width,height,40,top,diagramWidth,diagramHeight,lines,panels?.Placements??three?.Placements??renderer.Placements,panels?.ProtectedRegions??(three is null?renderer.ProtectedRegions:[]),three,
            panels?.ReviewAudit??new{dimension_bindings=renderer.DimensionBindings,projection=renderer.ProjectionAudit,coordinate_system="diagram-local pixels",plane_labels=PlaneConfigurations.Is(example.Scene)?"visible plane letters preserved":"hidden deterministic IDs; visible relations use vertex strings",point_leaders=false});
    }
    private static IEnumerable<string> Wrap(Graphics g,Font font,string text,int width)
    {
        string line="";
        foreach(string word in text.Split(' '))
        {
            string next=line.Length==0?word:line+" "+word;
            if(g.MeasureString(next,font).Width>width&&line.Length>0){yield return line;line=word;}else line=next;
        }
        if(line.Length>0)yield return line;
    }
    private static void SelfTest()
    {
        var modes=new HashSet<string>();
        foreach(var family in Catalog)for(int k=0;k<20;k++)
        {
            var rng=new Random(202610+k*101);var s=ThreeViews.IsFamily(family.Id)?ThreeViews.Create(family.Id,rng):Templates.Create(family.Id,rng,-.52,.35);bool empty=k%3==0;var e=TextConditions.Apply(s,rng,false,empty);TextConditions.RebindEvidence(s);
            if(!empty)e=MultipleConditions.Expand(e,2,rng,false);
            TextConditions.RebindEvidence(s);
            if((Target(s,new())["text_cdl"].Length==0)!=empty||(e.GivenProse.Length==0)!=empty)throw new Exception("Wrong given/empty mode");
            if(e.GivenProse.Any(p=>p.Contains("Equal(")||p.Contains("VolumeOf")))throw new Exception("CDL leaked into image prose");modes.Add(e.Mode);
        }
        Console.WriteLine($"PASS: {Catalog.Length} families x 20 mixed conditions; modes: {string.Join(',',modes.Order())}");
    }
    private static HashSet<int> EmptySchedule(Family[] families,int count,string split,int seed)
    {
        int total=split switch{"train"=>643,"validation" or "iid_test" or "composition_test"=>80,"visual_test"=>81,_=>(int)Math.Round(count*205.0/1276)};
        var rng=new Random(seed);var tri=Enumerable.Range(0,count).Where(i=>ThreeViews.IsFamily(families[i%families.Length].Id)).OrderBy(_=>rng.Next()).ToArray();
        var result=tri.Take(Math.Min(total,(int)Math.Round(tri.Length*.8))).ToHashSet();
        var rest=Enumerable.Range(0,count).Where(i=>!ThreeViews.IsFamily(families[i%families.Length].Id)).OrderBy(_=>rng.Next());
        foreach(int i in rest.Take(total-result.Count))result.Add(i);
        if(result.Count!=total)throw new InvalidDataException("Empty text schedule cannot meet budget");return result;
    }
    private static int[] ConditionSchedule(Family[] families,int count,string split,HashSet<int> empty,int seed)
    {
        int single=split switch{"train"=>1157,"validation" or "iid_test" or "composition_test"=>145,"visual_test"=>143,_=>(int)Math.Round(count*369.0/1276)};
        var rng=new Random(seed);var one=Enumerable.Range(0,count).Where(i=>!empty.Contains(i)).OrderBy(_=>rng.Next()).Take(single).ToHashSet();
        return Enumerable.Range(0,count).Select(i=>empty.Contains(i)?0:one.Contains(i)?1:rng.Next(2,MultipleConditions.Maximum(families[i%families.Length].Id)+1)).ToArray();
    }
}
