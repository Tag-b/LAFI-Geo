using HilbertAligned;
using HilbertText;
using System.Text;
using System.Text.Json;

namespace HilbertFull;

public static class ReviewReplay
{
    static JsonElement Read(string path)=>JsonDocument.Parse(File.ReadAllText(path)).RootElement.Clone();
    static T Get<T>(JsonElement p,string key)=>p.GetProperty(key).Deserialize<T>(Program.Json)!;
    static bool SameFacts(Dictionary<string,string[]> a,Dictionary<string,string[]> b)
    {
        a=RepairContract.StandalonePartialSolids(RepairContract.StandaloneHemispheres(a));
        b=RepairContract.StandalonePartialSolids(RepairContract.StandaloneHemispheres(b));
        return a.Keys.Order().SequenceEqual(b.Keys.Order())&&a.All(k=>k.Value.Order().SequenceEqual(b[k.Key].Order()));
    }

    static TextExample Recreate(JsonElement record,double yaw,double elevation)
    {
        string family=record.GetProperty("family").GetString()!;
        bool unlabeled=record.GetProperty("unlabeled_geometry").GetBoolean(),hasText=record.GetProperty("has_image_text").GetBoolean();
        bool visual=record.GetProperty("split").GetString()=="visual_test";
        var rng=new Random(record.GetProperty("sample_seed").GetInt32());
        NaturalPolicy.Unlabeled=unlabeled;
        NaturalPolicy.Horizontal=unlabeled&&(family is "two_cylinders" or "three_cylinders" or "cone_cylinder" or "cylinder_sphere")&&rng.Next(2)==0;
        // Replay every original random draw before overriding only the camera.
        _=unlabeled?rng.Next(-68,-15):visual?rng.Next(18,68):rng.Next(-68,-15);
        _=visual?rng.Next(32,44):rng.Next(17,35);_=rng.Next(4);
        bool three=ThreeViews.IsFamily(family),extra=ExtendedTemplates.Ids.Contains(family);
        var scene=extra?ExtendedTemplates.Create(family,rng,yaw,elevation):three?ThreeViews.Create(family,rng):Templates.Create(family,rng,yaw,elevation);
        string originalGeometry=Program.HashText(JsonSerializer.Serialize(new{points=scene.Points,solids=scene.Solids},Program.Json));
        if(originalGeometry!=record.GetProperty("geometry_key").GetString()&&!family.EndsWith("_net"))throw new InvalidDataException("Replay geometry mismatch: "+family);
        bool empty=!hasText||(three&&rng.Next(100)<80);
        TextExample example;
        if(extra)example=ExtendedConditions.Apply(scene,family,rng,visual,rng.Next(1,5),empty).Example;
        else example=MultipleConditions.Expand(TextConditions.Apply(scene,rng,visual,empty),empty?0:rng.Next(1,6),rng,visual);
        if(empty)example=example with{Request="",Mode=extra?example.Mode:"diagram_only_empty_text"};
        TextConditions.RebindEvidence(scene);
        if(family.EndsWith("_net"))
        {
            // Net-panel spacing depends on the camera, but every component's
            // physical geometry must stay identical up to translation.
            var oldPoints=Get<NamedPoint[]>(record.GetProperty("payload"),"coordinates_for_audit_only").ToDictionary(p=>p.Name,p=>p.Position);
            var netKinds=new[]{"BoxNet","TriNet","PyramidNet","Sector"};
            var netNames=scene.Solids.Where(s=>netKinds.Contains(s.Type)).SelectMany(s=>s.Names).SelectMany(s=>s.Select(c=>c.ToString())).ToHashSet();
            foreach(bool net in new[]{true,false})
            {
                var group=scene.Points.Where(p=>netNames.Contains(p.Name)==net).ToArray();
                if(group.Length==0)throw new InvalidDataException("Missing replay panel");
                var shift=group[0].Position-oldPoints[group[0].Name];
                if(group.Any(p=>((p.Position-oldPoints[p.Name])-shift).Norm>1e-6))throw new InvalidDataException("Net panel geometry changed instead of only its placement");
            }
        }
        var originalNames=Get<Dictionary<string,string>>(record.GetProperty("payload"),"name_map");
        if(!SameFacts(Program.Target(scene,originalNames),Get<Dictionary<string,string[]>>(record,"target_cdl")))
            throw new InvalidDataException("Replay target mismatch: "+family);
        for(int i=0;i<scene.Measures.Count;i++)scene.Measures[i]=scene.Measures[i] with{Prefix=""};
        return example;
    }

    public static void Run(string[] args)
    {
        string Opt(string key){int i=Array.IndexOf(args,key);if(i<0||i+1>=args.Length)throw new ArgumentException(key+" required");return args[i+1];}
        string output=Path.GetFullPath(Opt("--output"));
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Refusing nonempty review output");
        string selection=Path.GetFullPath(Opt("--review-manifest"));
        var entries=File.ReadLines(selection).Where(l=>!string.IsNullOrWhiteSpace(l)).Select(l=>JsonDocument.Parse(l).RootElement.Clone()).ToArray();
        Directory.CreateDirectory(output);
        foreach(string d in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(output,d));
        using var manifest=new StreamWriter(Path.Combine(output,"manifest.jsonl"),false,new UTF8Encoding(false));
        using var parser=new StreamWriter(Path.Combine(output,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));
        using var messages=new StreamWriter(Path.Combine(output,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        var failures=new List<object>();int completed=0;
        foreach(var entry in entries)
        {
            int number=entry.GetProperty("number").GetInt32();string recordPath=entry.GetProperty("record_path").GetString()!;
            var record=Read(recordPath);var payload=record.GetProperty("payload");
            string family=record.GetProperty("family").GetString()!,sourceId=record.GetProperty("id").GetString()!,id=$"hr9_review_{number:00000}";
            var names=Get<Dictionary<string,string>>(payload,"name_map");var display=Get<Dictionary<string,string>>(payload,"display_name_map");
            bool hasText=record.GetProperty("has_image_text").GetBoolean(),unlabeled=record.GetProperty("unlabeled_geometry").GetBoolean();
            bool usedUnlabeled=unlabeled;
            string ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json";
            byte[]? png=null;object? audit=null;Dictionary<string,string[]>? target=null;string? error=null;
            double usedYaw=0,usedElevation=0;int cameraAttempt=0;Dictionary<string,string> aliases=new();Scene? finalScene=null;
            List<Placement> placements=[];List<ProseLine> prose=[];object? evidence=null;
            if(payload.GetProperty("schema").GetString()=="process")
            {
                var sample=Get<HilbertNets.Sample>(payload,"sample");sample.labels_for_audit_only.Clear();sample.anchors_for_audit_only.Clear();
                using var renderer=new HilbertNets.Renderer(sample);png=renderer.RenderPng();target=Get<Dictionary<string,string[]>>(record,"target_cdl");
                audit=new{renderer="existing_process_renderer",geometry_replayed_from_record=true};
                evidence=new{schema="process",sample,name_map=names,display_name_map=display};
            }
            else
            {
                double originalYaw=payload.GetProperty("camera").GetProperty("yaw").GetDouble(),originalElevation=payload.GetProperty("camera").GetProperty("elevation").GetDouble();
                var cameras=new List<(double yaw,double elevation)>{(originalYaw,originalElevation)};
                if(!ThreeViews.IsFamily(family))
                    foreach(double y in new[]{-38.0,-52.0,-27.0,-64.0,-44.0,-16.0,-74.0})foreach(double e in new[]{12.0,8.0,16.0,24.0,28.0,36.0,20.0,42.0})cameras.Add((y*Math.PI/180,e*Math.PI/180));
                foreach(var camera in cameras)
                {
                    cameraAttempt++;
                    try
                    {
                        var example=Recreate(record,camera.yaw,camera.elevation);
                        aliases=ReviewPolicy.Normalize(example.Scene);
                        example=example with{GivenProse=example.GivenProse.Select(s=>Scene.Rename(s,aliases)).ToArray(),Request=Scene.Rename(example.Request,aliases)};
                        usedUnlabeled=unlabeled||RepairPolicy.ForceUnlabeled(family,hasText);NaturalPolicy.Unlabeled=usedUnlabeled;
                        example=SimpleNumbers.Apply(RepairPolicy.Apply(example,family,hasText));
                        names=usedUnlabeled?NaturalPolicy.CanonicalNames(example.Scene):Get<Dictionary<string,string>>(payload,"name_map");
                        display=usedUnlabeled?new Dictionary<string,string>(names):Get<Dictionary<string,string>>(payload,"display_name_map");
                        RepairPolicy.AssignHiddenPlaneNames(example.Scene,names,display);
                        var picture=Program.Draw(example,display,example.GivenProse.Select(s=>Scene.Rename(s,display)).ToArray(),Scene.Rename(example.Request,display),false,new Random(20261019+number),camera.yaw,camera.elevation,family);
                        png=picture.Png;target=Program.Target(example.Scene,names);finalScene=example.Scene;
                        bool printedLanguage=picture.ProseLines.Count>0||picture.Placements.Any(p=>p.Kind=="view_title");
                        if(printedLanguage!=hasText)throw new InvalidDataException("Review language quota changed");
                        usedYaw=camera.yaw;usedElevation=camera.elevation;audit=picture.ReviewAudit;
                        placements=picture.Placements.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY}).ToList();prose=picture.ProseLines;
                        evidence=new{
                            schema="reviewed_scene",name_map=names,display_name_map=display,aliases,physical_geometry_verified=true,
                            repairs=example.Scene.Repairs,unlabeled_geometry=usedUnlabeled,variables_for_audit_only=example.Variables,quantity_expressions_for_audit_only=example.QuantityExpressions,
                            camera=new{yaw=usedYaw,elevation=usedElevation},camera_attempt=cameraAttempt,
                            coordinates_for_audit_only=example.Scene.Points,solids_for_audit_only=example.Scene.Solids,
                            planes_for_audit_only=example.Scene.Planes,circles_for_audit_only=example.Scene.Circles,
                            net_vertex_correspondence=example.Scene.ReviewNetVertices,net_edge_correspondence=example.Scene.ReviewNetEdges,
                            measures_for_audit_only=example.Scene.Measures,clause_evidence=example.Scene.Clauses,
                            strokes_for_audit_only=example.Scene.Strokes,marks_for_audit_only=example.Scene.Marks,
                            diagram_free_text_for_audit_only=example.Scene.Texts,parameters_for_audit_only=example.Scene.Parameters,
                            image_width=picture.Width,image_height=picture.Height,diagram_x=picture.DiagramX,diagram_y=picture.DiagramY,
                            embedded_prose=example.GivenProse.Select(s=>Scene.Rename(s,display)).ToArray(),question_request=Scene.Rename(example.Request,display),
                            text_placements=placements,prose_placements=prose,
                            protected_regions=picture.ProtectedRegions.Select(p=>p with{X=p.X+picture.DiagramX,Y=p.Y+picture.DiagramY})
                        };
                        error=null;break;
                    }
                    catch(InvalidDataException ex){error=ex.Message;png=null;target=null;}
                }
            }
            if(png is null||target is null)
            {
                failures.Add(new{number,source_id=sourceId,family,error,attempts=cameraAttempt});
                Console.WriteLine(JsonSerializer.Serialize(new{number,source_id=sourceId,status="REVIEW_RENDER_REJECTED",error}));continue;
            }
            target=RepairContract.Target(target);
            string targetText=JsonSerializer.Serialize(target,Program.Json),imageHash=Program.Hash(png);
            File.WriteAllBytes(Path.Combine(output,ip),png);Program.Write(Path.Combine(output,cp),target);
            var row=new{id,number,split="review",family,has_image_text=hasText,unlabeled_geometry=usedUnlabeled,
                image_path=ip,cdl_path=cp,record_path=rp,image_sha256=imageHash,target_sha256=Program.HashText(targetText),
                source_id=sourceId,source_record_path=recordPath,source_image_path=entry.GetProperty("image_path").GetString(),
                source_geometry_key=record.GetProperty("geometry_key").GetString(),source_group=entry.GetProperty("source_group").GetString(),
                previous_review_number=entry.GetProperty("previous_review_number"),replaces_source_id=entry.TryGetProperty("replaces_source_id",out var replaced)?replaced.GetString():null,
                replacement_reason=entry.TryGetProperty("replacement_reason",out var replacementReason)?replacementReason.GetString():null,human_audit_status="not_reviewed"};
            Program.Write(Path.Combine(output,rp),new{metadata=row,target_cdl=target,
                source_target_cdl=Get<Dictionary<string,string[]>>(record,"target_cdl"),
                review_policy=ReviewPolicy.Version,review_render_audit=audit,geometry_context=ReviewPolicy.ShapeContext(family,finalScene),payload=evidence});
            manifest.WriteLine(JsonSerializer.Serialize(row,Program.Json));
            parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=FullProgram.Instruction,target_text=targetText,target_cdl=target},Program.Json));
            messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+FullProgram.Instruction},new{role="assistant",content=targetText}}},Program.Json));
            completed++;Console.WriteLine(JsonSerializer.Serialize(new{number,source_id=sourceId,family,status="GENERATED",camera_attempt=cameraAttempt,aliases=aliases.Count}));
        }
        manifest.Flush();parser.Flush();messages.Flush();
        string sourceRoot=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
        var sourceHashes=Directory.EnumerateFiles(sourceRoot,"*",SearchOption.AllDirectories)
            .Where(p=>new[]{".cs",".csproj",".md"}.Contains(Path.GetExtension(p))
                &&!p.Contains(Path.DirectorySeparatorChar+"bin"+Path.DirectorySeparatorChar)
                &&!p.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)
                &&!Path.GetRelativePath(sourceRoot,p).StartsWith("development"))
            .ToDictionary(p=>Path.GetRelativePath(sourceRoot,p).Replace('\\','/'),p=>Program.Hash(File.ReadAllBytes(p)));
        Program.Write(Path.Combine(output,"protocol.json"),new{
            name="Hilbert-CSharp-Reviewed-v9-50-review",review_policy=ReviewPolicy.Version,instruction=FullProgram.Instruction,
            selected=entries.Length,completed,selection_sha256=Program.Hash(File.ReadAllBytes(selection)),
            status=failures.Count==0?"GENERATED_FOR_HUMAN_REVIEW":"PARTIAL_RENDER_REJECTIONS",failures,
            original_v6_untouched=true,model_inference_performed=false,training_performed=false,
            selection_scope="Development review set, not an independent test set. 30 previously reviewed cases and 20 previously unreviewed training cases.",
            image_text_ratio=entries.Count(e=>Read(e.GetProperty("record_path").GetString()!).GetProperty("has_image_text").GetBoolean())/(double)entries.Length,
            modifications="Source geometry verified before repairs. Versioned changes include view rejection, condition selection/transfer to prose, subspan measurements, equivalent outer cuboid edges, canonical identities and hemisphere radius display. These are not universally unchanged-target layout pairs.",
            paired_v7_geometry_count=entries.Count(e=>!e.TryGetProperty("replaces_source_id",out _)),
            explicit_parameter_replacements=entries.Where(e=>e.TryGetProperty("replaces_source_id",out _)).Select(e=>new{number=e.GetProperty("number").GetInt32(),old_source=e.GetProperty("replaces_source_id").GetString(),new_source=e.GetProperty("source_id").GetString(),reason=e.GetProperty("replacement_reason").GetString()}).ToArray(),
            label_policy="No pi or circle labels. Planes use deterministic hidden IDs with actual vertex strings in visible relations. Connected cylinders use unlabeled component diagrams and canonical identities. No point-name leaders or dimension extension lines.",
            partial_solids="Hemisphere, HalfCone, HalfCylinder, QuarterCylinder and ThreeQuarterCylinder are standalone image_cdl entities; do not also emit a same-object full solid. Use evaluate.taskgeocdl_extended_v14.schema.",
            source_sha256=sourceHashes,application_sha256=Program.Hash(File.ReadAllBytes(typeof(ReviewReplay).Assembly.Location))});
        if(failures.Count>0)throw new InvalidDataException($"Only {completed}/{entries.Length} rendered unambiguously; inspect protocol failures.");
    }
}
