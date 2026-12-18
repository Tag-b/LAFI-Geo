using HilbertAligned;
using HilbertText;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HilbertFull;

public static class FullProgram
{
    static readonly Family[] HistoricalCatalog=Program.Catalog.Concat(ExtendedTemplates.Catalog).Concat(NetAdapter.Catalog).Concat(new[]{"partial_cylinder","sector","polygon_area","similar_spheres","spherical_cavity"}.Select(x=>new Family(x,"reviewed_v11",[]))).ToArray();
    public static readonly Family[] Catalog=HistoricalCatalog.Select(f=>f with{CompositionOnly=false,Group=f.CompositionOnly?"composites":f.Group}).Concat(FocusedV13.Families.Where(f=>!HistoricalCatalog.Any(h=>h.Id==f)).Select(f=>new Family(f,"reviewed_v14",[]))).Concat(BlockInventories.Families.Select(f=>new Family(f,"inventory_v16",[]))).ToArray();
    public static readonly string Instruction=DatasetV15Policy.Instruction;
    static string Hash(object value)=>Program.HashText(JsonSerializer.Serialize(value,Program.Json));
    static Dictionary<string,string> Names(IEnumerable<string> keys,Random rng)
    {
        var all=keys.Distinct().Order().ToArray();if(all.Length>26)throw new InvalidDataException("Too many canonical entities");
        var letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ".Select(c=>c.ToString()).OrderBy(_=>rng.Next()).ToArray();
        return all.Select((n,i)=>(n,letters[i])).ToDictionary(p=>p.n,p=>p.Item2);
    }
    static Dictionary<string,string> Display(Dictionary<string,string> names,string style)=>names.ToDictionary(p=>p.Key,p=>p.Value+(style switch{"subscript1"=>"₁","subscript2"=>"₂","prime"=>"′",_=>""}));
    public static void Main(string[] args)
    {
        if (args.Contains("--check")) { BalancedDatasetPolicy.RunChecks(); return; }
        Generate(args);
    }

    static void Generate(string[] args)
    {
        string Opt(string key, string fallback)
        {
            int index = Array.IndexOf(args, key);
            if (index < 0) return fallback;
            if (index + 1 >= args.Length) throw new ArgumentException(key + " requires a value");
            return args[index + 1];
        }
        SimpleNumbers.Enabled = true;
        if (!args.Contains("--output")) throw new ArgumentException("--output NEW_DIRECTORY required");
        string root = Path.GetFullPath(Opt("--output", ""));
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new IOException("Refusing nonempty output directory: " + root);
        bool smoke = args.Contains("--smoke");
        int seed = int.Parse(Opt("--seed", "42"));
        int perFamily = int.Parse(Opt("--per-template", "1"));
        int trainCount = int.Parse(Opt("--train-count", "5000"));
        int validationCount = int.Parse(Opt("--validation-count", "500"));
        int testCount = int.Parse(Opt("--test-count", "500"));
        if (perFamily < 1 || trainCount < Catalog.Length || validationCount < Catalog.Length || testCount < Catalog.Length)
            throw new ArgumentException("Every split must cover every template");
        string? replayRoot = args.Contains("--replay-from") ? Path.GetFullPath(Opt("--replay-from", "")) : null;
        Dictionary<string,JsonElement[]>? replayRows = null;
        if (replayRoot is not null)
        {
            if (smoke || args.Contains("--seed") || args.Contains("--exclude-manifest"))
                throw new ArgumentException("Replay uses the released sample seeds and split schedule");
            using var replayProtocol = JsonDocument.Parse(File.ReadAllText(Path.Combine(replayRoot, "protocol.json")));
            var protocol = replayProtocol.RootElement;
            if (protocol.GetProperty("instruction").GetString() != Instruction)
                throw new InvalidDataException("Released dataset instruction differs");
            seed = protocol.GetProperty("seed").GetInt32();
            var splitCounts = protocol.GetProperty("expected_counts");
            trainCount = splitCounts.GetProperty("train").GetInt32();
            validationCount = splitCounts.GetProperty("validation").GetInt32();
            testCount = splitCounts.GetProperty("test").GetInt32();
            if ((trainCount, validationCount, testCount) != (5000, 500, 500) || seed != 2026102503)
                throw new InvalidDataException("Expected the published SolidGeoCDL split and generation seed");
            replayRows = File.ReadLines(Path.Combine(replayRoot,"manifest.jsonl"))
                .Select(line => { using var document = JsonDocument.Parse(line); return document.RootElement.Clone(); })
                .GroupBy(row => row.GetProperty("split").GetString()!)
                .ToDictionary(group => group.Key, group => group.ToArray());
            if (replayRows.Count != 3 || replayRows["train"].Length != trainCount ||
                replayRows["validation"].Length != validationCount || replayRows["test"].Length != testCount)
                throw new InvalidDataException("Unexpected released manifest counts");
        }
        string sourceRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
        string repoRoot=Path.GetFullPath(Path.Combine(sourceRoot,".."));
        var excluded=new HashSet<string>();var excludedPng=new HashSet<string>();var excludedProfiles=new HashSet<string>();var exclusionInfo=new List<object>();
        foreach(int option in Enumerable.Range(0,args.Length).Where(i=>args[i]=="--exclude-manifest"))
        {
            if(option+1>=args.Length)throw new ArgumentException("--exclude-manifest requires a manifest path");
            string file=Path.GetFullPath(args[option+1]);
            foreach(string line in File.ReadLines(file))
            {
                if(string.IsNullOrWhiteSpace(line))continue;
                using var record=JsonDocument.Parse(line);excluded.Add(record.RootElement.GetProperty("geometry_key").GetString()!);if(record.RootElement.TryGetProperty("image_sha256",out var ih))excludedPng.Add(ih.GetString()!);if(record.RootElement.TryGetProperty("parameter_group_key",out var profile))excludedProfiles.Add(profile.GetString()!);
            }
            exclusionInfo.Add(new{path=file,sha256=Program.Hash(File.ReadAllBytes(file))});
        }
        var files=Directory.EnumerateFiles(sourceRoot,"*",SearchOption.AllDirectories).Where(p=>new[]{".cs",".csproj",".py",".json",".md",".ps1"}.Contains(Path.GetExtension(p))&&!p.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar)&&!p.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)&&!Path.GetRelativePath(sourceRoot,p).StartsWith("development"));
        var sourceHashes=files.ToDictionary(p=>Path.GetRelativePath(sourceRoot,p).Replace('\\','/'),p=>Program.Hash(File.ReadAllBytes(p)));
        Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(root,"exports"));
        var splits=smoke?new[]{("preview",Catalog.Length*perFamily)}:new[]{("train",trainCount),("validation",validationCount),("test",testCount)};
        string schemaRoot=Path.Combine(repoRoot,"lafi_geo","evaluation","cdl");
        var annotationHashes=Directory.EnumerateFiles(schemaRoot,"*",SearchOption.TopDirectoryOnly)
            .Where(path=>Path.GetExtension(path) is ".py" or ".json")
            .ToDictionary(path=>Path.GetRelativePath(repoRoot,path).Replace('\\','/'),path=>Program.Hash(File.ReadAllBytes(path)));
        Program.Write(Path.Combine(root,"protocol.json"),new{
            name="SolidGeoCDL",seed,smoke,replay=replayRoot is not null,
            instruction=Instruction,catalog=Catalog,generated_catalog=Catalog.Select(f=>f.Id).ToArray(),
            schema_version=RepairContract.SchemaVersion,
            expected_counts=splits.ToDictionary(x=>x.Item1,x=>x.Item2),
            template_balance=new{policy="equal_template_quotas",maximum_count_difference=1,all_templates_in_every_split=true,
                variant_counts=Catalog.Where(f=>BalancedDatasetPolicy.VariantCount(f.Id).HasValue).ToDictionary(f=>f.Id,f=>BalancedDatasetPolicy.VariantCount(f.Id)!.Value)},
            image_text_policy=new{ratio=0.30,selection="Mandatory prose slots first; remaining slots balanced across templates."},
            source_sha256=sourceHashes,application_sha256=Program.Hash(File.ReadAllBytes(typeof(FullProgram).Assembly.Location)),
            annotation_dependencies_sha256=annotationHashes,excluded_geometry_manifests=exclusionInfo,
            input="One rendered image and the fixed parsing instruction.",
            split_policy="Every template is represented in each split. Geometry keys, image hashes and conservative parameter groups are globally unique.",
            numeric_policy="Physically sampled quantities are preserved; visible numbers use at most two decimal places."
        });
        var profiles=new HashSet<string>();var geometries=new HashSet<string>();var images=new HashSet<string>();var counts=new Dictionary<string,int>();var rejects=new Dictionary<string,int>();int global=0,replayImageHashMismatches=0;
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        foreach(var (split,total) in splits)
        {
            foreach(string d in new[]{"images","cdl","records"})Directory.CreateDirectory(Path.Combine(root,split,d));
            var families=BalancedDatasetPolicy.Schedule(Catalog,total,unchecked(seed+global),counts);
            var languageSchedule=BalancedDatasetPolicy.LanguageSchedule(families,unchecked(seed+global+407),counts);
            var unlabeledSchedule=NaturalPolicy.Schedule(families,languageSchedule,total,unchecked(seed+global+887));
            using var parser=new StreamWriter(Path.Combine(root,"exports",split+".parser.jsonl"),false,new UTF8Encoding(false));
            using var messages=new StreamWriter(Path.Combine(root,"exports",split+".messages.jsonl"),false,new UTF8Encoding(false));
            for(int i=0;i<total;i++)
            {
                var f=families[i%families.Length];bool hasImageText=languageSchedule[i],unlabeled=unlabeledSchedule[i]||RepairPolicy.ForceUnlabeled(f.Id,languageSchedule[i]);bool accepted=false;
                string id=$"sgcdl_{split}_{i+1:00000}";
                JsonElement? replayRecord=null;
                if (replayRows is not null)
                {
                    var entry=replayRows[split][i];
                    id=entry.GetProperty("id").GetString()!;
                    if (!Regex.IsMatch(id,"^[A-Za-z0-9_-]+$") || entry.GetProperty("family").GetString()!=f.Id ||
                        entry.GetProperty("has_image_text").GetBoolean()!=hasImageText)
                        throw new InvalidDataException("Released template schedule differs at " + id);
                    using var record=JsonDocument.Parse(File.ReadAllText(Path.Combine(replayRoot!,split,"records",id+".json")));
                    replayRecord=record.RootElement.Clone();
                    if (replayRecord.Value.GetProperty("id").GetString()!=id)
                        throw new InvalidDataException("Released record ID differs: " + id);
                }
                NaturalPolicy.Unlabeled=unlabeled;NaturalPolicy.Horizontal=false;
                int attemptLimit=replayRecord is null?1000:1;
                for(int attempt=0;attempt<attemptLimit&&!accepted;attempt++)
                {
                    int sampleSeed=replayRecord is JsonElement saved?saved.GetProperty("sample_seed").GetInt32():unchecked(seed+global*1009+attempt*9719);
                    var rng=new Random(sampleSeed);bool visual=false;
                    NaturalPolicy.Horizontal=unlabeled&&(f.Id is "two_cylinders" or "three_cylinders" or "cone_cylinder" or "cylinder_sphere")&&rng.Next(2)==0;
                    double yaw=(unlabeled?rng.Next(-68,-15):visual?rng.Next(18,68):rng.Next(-68,-15))*Math.PI/180,elevation=(RepairPolicy.LowHemisphereView(f.Id)?rng.Next(8,19):visual?rng.Next(32,44):rng.Next(8,42))*Math.PI/180;
                    string style=new[]{"plain","subscript1","subscript2","prime"}[rng.Next(4)];
                    string ip=$"{split}/images/{id}.png",cp=$"{split}/cdl/{id}.json",rp=$"{split}/records/{id}.json";
                    byte[] png;object payload;Dictionary<string,string[]> target;string geometryKey;Dictionary<string,string> names;object diversity;
                    try
                    {
                        if(BlockInventories.Families.Contains(f.Id)){
                            var item=BlockInventories.CreateForFull(f.Id,rng,hasImageText,visual);png=item.Png;target=item.Target;payload=item.Payload;diversity=item.Diversity;geometryKey=item.GeometryKey;names=new();unlabeled=true;
                        }
                        else if(DatasetV15Policy.Focused.Contains(f.Id))
                        {
                            int? annotationVariant=BalancedDatasetPolicy.Variant(f.Id,counts.GetValueOrDefault(f.Id));
                            var focused=FocusedV13.CreateForFull(f.Id,rng,hasImageText,visual,excluded,annotationVariant);
                            png=focused.Png;target=focused.Target;payload=focused.Payload;diversity=focused.Diversity;geometryKey=focused.GeometryKey;names=new();unlabeled=true;
                            if(geometries.Contains(geometryKey))throw new InvalidDataException("duplicate_focused_geometry");
                        }
                        else if(HilbertReviewedV11.Program.DatasetFamilies.Contains(f.Id))
                        {
                            var reviewed=HilbertReviewedV11.Program.CreateDatasetDrawing(f.Id,rng,hasImageText,visual,excluded);
                            png=reviewed.Png;target=reviewed.Target;payload=reviewed.Payload;diversity=reviewed.Diversity;geometryKey=reviewed.GeometryKey;names=new();unlabeled=true;
                            if(geometries.Contains(geometryKey))throw new InvalidDataException("duplicate_or_previous_geometry");
                        }
                        else if(f.Id.StartsWith("process_"))
                        {
                            var probe=HilbertNets.Templates.Make(f.Id[8..],global,sampleSeed);
                            names=Names(probe.parts_for_audit_only.SelectMany(p=>p.points.Keys),rng);var displayed=Display(names,style);
                            var sample=NetAdapter.Create(f.Id,global,sampleSeed,rng,displayed);
                            geometryKey=Hash(new{parts=sample.parts_for_audit_only.OrderBy(p=>p.kind).Select(p=>new{p.kind,p.radius,p.height,p.width,p.angle_degrees,p.points})});
                            if(geometries.Contains(geometryKey)||excluded.Contains(geometryKey)){Reject("duplicate_or_previous_geometry");continue;}
                            using(var renderer=new HilbertNets.Renderer(sample))png=renderer.RenderPng();
                            target=sample.target_cdl.ToDictionary(p=>p.Key,p=>p.Value.Select(c=>Scene.Rename(c,names)).ToArray());
                            if(!hasImageText)throw new InvalidDataException("Process text must count toward the language quota");
                            payload=new{schema="process",sample,name_map=names,display_name_map=displayed};
                            diversity=new{style,layout=sample.layout,swap_inputs=sample.swap_inputs,ellipse_ratio=sample.ellipse_ratio,profile="process",
                                parameter_set=Hash(sample.parts_for_audit_only.OrderBy(p=>p.kind).Select(p=>new{p.kind,p.radius,p.height,p.width,p.angle_degrees}))};
                        }
                        else
                        {
                            bool three=ThreeViews.IsFamily(f.Id),extra=ExtendedTemplates.Ids.Contains(f.Id);
                            int? radialVariant=ThreeViews.BalancedRadialVariant(f.Id,counts.GetValueOrDefault(f.Id));
                            bool plane=PlaneConfigurations.IsFamily(f.Id);
                            var scene=plane?PlaneConfigurations.Create(f.Id,rng,yaw,elevation,counts.GetValueOrDefault(f.Id)%PlaneConfigurations.VariantCount):extra?ExtendedTemplates.Create(f.Id,rng,yaw,elevation):three?ThreeViews.Create(f.Id,rng,radialVariant):Templates.Create(f.Id,rng,yaw,elevation);
                            if(f.Id.EndsWith("_net"))
                            {
                                var netKinds=new[]{"BoxNet","TriNet","PyramidNet","Sector"};
                                var netNames=scene.Solids.Where(s=>netKinds.Contains(s.Type)).SelectMany(s=>s.Names).SelectMany(n=>n.Select(c=>c.ToString())).ToHashSet();
                                var net=scene.Points.Where(p=>netNames.Contains(p.Name)).ToArray();
                                var body=scene.Points.Where(p=>!netNames.Contains(p.Name)).ToArray();
                                double Project(NamedPoint p)=>p.Position.X*Math.Cos(yaw)-p.Position.Y*Math.Sin(yaw);
                                if(body.Min(Project)<=net.Max(Project)||body.Min(p=>p.Position.X)<=net.Max(p=>p.Position.X))
                                    throw new InvalidDataException("Net/body separation requires resampling");
                            }
                            geometryKey=Hash(new{points=scene.Points,solids=scene.Solids});
                            if(geometries.Contains(geometryKey)||excluded.Contains(geometryKey)){Reject("duplicate_or_previous_geometry");continue;}
                            // Keep all six radial spans visible; view titles already
                            // satisfy this family's printed-language requirement.
                            bool empty=ThreeViews.HasRadialVariants(f.Id)||!hasImageText||(three&&rng.Next(100)<80);
                            TextExample example;List<Binding> bindings=[];
                            if(extra)
                            {var e=ExtendedConditions.Apply(scene,f.Id,rng,visual,rng.Next(1,5),empty);example=e.Example;bindings=e.Bindings;}
                            else if(plane)example=TextConditions.Apply(scene,rng,visual,empty);
                            else example=MultipleConditions.Expand(TextConditions.Apply(scene,rng,visual,empty),empty?0:rng.Next(1,6),rng,visual);
                            if(empty)example=example with{Request="",Mode=extra?example.Mode:"diagram_only_empty_text"};
                            if(!hasImageText&&(example.GivenProse.Length>0||scene.Clauses.Any(c=>c.Section=="text_cdl")))
                                throw new InvalidDataException("Hidden prose condition in no-language sample");
                            TextConditions.RebindEvidence(scene);
                            example=ReviewPolicy.Normalize(example);
                            example=RepairPolicy.Apply(example,f.Id,hasImageText);
                            example=SimpleNumbers.Apply(example);
                            unlabeled|=RepairPolicy.ForceUnlabeled(f.Id,hasImageText);NaturalPolicy.Unlabeled=unlabeled;
                            if(plane){unlabeled=false;NaturalPolicy.Unlabeled=false;style="plain";PlaneConfigurations.Check(scene);}
                            names=three?ThreeViews.Names(f.Id):unlabeled?NaturalPolicy.CanonicalNames(scene):scene.Names(rng);if(three||unlabeled)style="plain";
                            foreach(int mi in Enumerable.Range(0,scene.Measures.Count))scene.Measures[mi]=scene.Measures[mi] with{Prefix=""};
                            var display=Display(names,style);RepairPolicy.AssignHiddenPlaneNames(scene,names,display);target=Program.Target(scene,names);
                            string[] given=example.GivenProse.Select(p=>Scene.Rename(p,display)).ToArray();string question=Scene.Rename(example.Request,display);
                            var picture=Program.Draw(example,display,given,question,visual,rng,yaw,elevation,f.Id);png=picture.Png;
                            bool printedLanguage=picture.ProseLines.Count>0||picture.Placements.Any(p=>p.Kind=="view_title");
                            if(printedLanguage!=hasImageText)throw new InvalidDataException("Rendered-language schedule mismatch");
                            payload=new{
                                schema=extra?"extended":"legacy",family=f.Id,target_cdl=target,canonical_cdl=Program.Target(scene,new()),name_map=names,display_name_map=display,
                                embedded_prose=given,canonical_given_prose=example.GivenProse,question_request=question,canonical_question_request=example.Request,
                                condition_mode=example.Mode,base_condition_mode=example.BaseMode,additional_given_audit=example.AdditionalGivens,
                                text_condition_count=target["text_cdl"].Length,input_representation=three?"three_orthographic_views":"solid_diagram",
                                entity_naming_policy=plane&&!PlaneConfigurations.ShowsVertices(scene)?"visible_plane_names":three?"canonical_virtual_entities_from_instruction":unlabeled?"canonical_unlabeled_from_instruction":"visible_point_names",
                                has_point_names=!three&&!unlabeled&&PlaneConfigurations.ShowsVertices(scene),drawing_orientation=NaturalPolicy.Horizontal?"horizontal":"vertical",dimension_line_policy=three?"orthographic dimensions with explicit witness endpoints and arrowheads":"near-edge numbers only; no dimension leaders or extension lines",
                                image_width=picture.Width,image_height=picture.Height,diagram_rect=new{x=picture.DiagramX,y=picture.DiagramY,width=picture.DiagramWidth,height=picture.DiagramHeight},
                                camera=new{yaw,elevation},prose_placements=picture.ProseLines,
                                text_placements=picture.Placements.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY}),
                                protected_regions=picture.ProtectedRegions.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY}),
                                orthographic_projection_for_audit_only=picture.Orthographic is null?null:new{panels=picture.Orthographic.Panels,strokes=picture.Orthographic.Strokes,dimensions=picture.Orthographic.Dimensions},
                                coordinates_for_audit_only=scene.Points,solids_for_audit_only=scene.Solids,planes_for_audit_only=scene.Planes,circles_for_audit_only=scene.Circles,
                                measures_for_audit_only=scene.Measures,marks_for_audit_only=scene.Marks,diagram_free_text_for_audit_only=scene.Texts,clause_evidence=scene.Clauses,
                                variable_values_for_audit_only=example.Variables,quantity_expressions_for_audit_only=example.QuantityExpressions,pre_repair_bindings_for_audit_only=bindings,
                                strokes_for_audit_only=scene.Strokes,parameters_for_audit_only=scene.Parameters,human_audit_status="not_reviewed",goal_answer_in_training_target=false
                                ,review_render_audit=picture.ReviewAudit,repairs=scene.Repairs,geometry_context=ReviewPolicy.ShapeContext(f.Id,scene),net_vertex_correspondence=scene.ReviewNetVertices,net_edge_correspondence=scene.ReviewNetEdges
                            };
                            diversity=new{style,yaw,elevation,profile=example.Mode,layout=scene.Parameters.GetValueOrDefault("layout_variant",0),
                                parameter_set=Hash(scene.Solids.Count>0?(object)scene.Solids.Select(s=>new{s.Type,s.Parameters}).ToArray():scene.Points.SelectMany((p,j)=>scene.Points.Take(j).Select(q=>Math.Round((p.Position-q.Position).Norm,7))).ToArray())};
                        }
                        if(excluded.Contains(geometryKey)){Reject("excluded_geometry");continue;}
                        target=RepairContract.Target(target);
                        DatasetV15Policy.CheckStructure(target);
                        string parameterSignature=DatasetV15Policy.ParameterSignature(payload),parameterGroupKey=Program.HashText(parameterSignature);
                        if(profiles.Contains(parameterGroupKey)||excludedProfiles.Contains(parameterGroupKey))throw new InvalidDataException("duplicate_conservative_parameter_group");
                        if(target.Values.SelectMany(x=>x).Any(x=>!SimpleNumbers.Short(x)))throw new InvalidDataException("Simple-number target requires resampling");
                        string imageHash=Program.Hash(png);if(images.Contains(imageHash)||excludedPng.Contains(imageHash)){Reject("duplicate_png");continue;}
                        string text=JsonSerializer.Serialize(target,Program.Json);
                        if (replayRecord is JsonElement expected)
                        {
                            foreach (var (field,actual) in new[]{("geometry_key",geometryKey),("parameter_group_key",parameterGroupKey),
                                ("target_sha256",Program.HashText(text))})
                                if (expected.GetProperty(field).GetString()!=actual)
                                    throw new IOException($"Replay {field} differs for {id}; check renderer environment and source.");
                            if (expected.GetProperty("image_sha256").GetString()!=imageHash)
                                replayImageHashMismatches++;
                            if (expected.GetProperty("unlabeled_geometry").GetBoolean()!=unlabeled)
                                throw new IOException("Replay labeling mode differs for " + id);
                        }
                        File.WriteAllBytes(Path.Combine(root,ip),png);Program.Write(Path.Combine(root,cp),target);
                        Program.Write(Path.Combine(root,rp),new{id,split,family=f.Id,has_image_text=hasImageText,unlabeled_geometry=unlabeled,geometry_key=geometryKey,image_path=ip,cdl_path=cp,target_cdl=target,
                            parameter_group_key=parameterGroupKey,parameter_signature=parameterSignature,image_sha256=imageHash,target_sha256=Program.HashText(text),sample_seed=sampleSeed,diversity,payload});
                        manifest.WriteLine(JsonSerializer.Serialize(new{id,split,family=f.Id,has_image_text=hasImageText,unlabeled_geometry=unlabeled,image_path=ip,cdl_path=cp,record_path=rp,geometry_key=geometryKey,parameter_group_key=parameterGroupKey,image_sha256=imageHash},Program.Json));
                        parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=Instruction,target_text=text,target_cdl=target},Program.Json));
                        messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+Instruction},new{role="assistant",content=text}}},Program.Json));
                        profiles.Add(parameterGroupKey);geometries.Add(geometryKey);images.Add(imageHash);counts[f.Id]=counts.GetValueOrDefault(f.Id)+1;accepted=true;global++;
                    }
                    catch(InvalidDataException e){if(replayRecord is not null)throw new IOException("Replay failed for " + id + ": " + e.Message,e);Reject(e.Message);}
                }
                if(!accepted)
                {
                    manifest.Flush();parser.Flush();messages.Flush();
                    Program.Write(Path.Combine(root,"generation_summary.json"),new{count=global,family_counts=counts,rejects,status="GENERATION_REJECTED",failed_family=f.Id});
                    throw new InvalidDataException("Attempts exhausted for "+f.Id);
                }
                if(global%100==0)Console.WriteLine($"Generated {global}: {split}/{f.Id}");
            }
            Console.WriteLine($"Completed {split}: {total}");
        }
        manifest.Flush();Program.Write(Path.Combine(root,"generation_summary.json"),new{count=global,family_counts=counts,rejects,replay_image_hash_mismatches=replayImageHashMismatches,status="GENERATED_VALIDATION_PENDING"});
        if (replayRows is not null) Console.WriteLine($"Replay PNG SHA-256 differences: {replayImageHashMismatches}/{global}");
        void Reject(string reason)=>rejects[reason]=rejects.GetValueOrDefault(reason)+1;
    }

}
