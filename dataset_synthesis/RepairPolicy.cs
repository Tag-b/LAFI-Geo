using HilbertAligned;
using HilbertText;
using System.Globalization;
using System.Text.RegularExpressions;

public static class RepairPolicy
{
    public const string Instruction=" Plane identifiers that are not printed are deterministic: sort their distinct vertex sets lexicographically after point-name normalization, and assign the first unused letters from UVWXYZABCDEFGHIJKLMNOPQRST, excluding point/circle identifiers. Plane relation labels may use the actual vertex strings instead of a separate plane letter. Connected two/three-cylinder diagrams use the fixed component-centre names A/B, C/D, E/F in bottom-to-top or left-to-right order, including distinct component circle identifiers at shared physical centres. An unlabeled right trapezoidal prism uses ABCD around the lower base (AB the long near edge, AD perpendicular to AB), EFGH directly above; I is the midpoint of DC and J its perpendicular foot on AB. Hidden plane names follow the same sorted-vertex rule. For triangular-prism images, a plain three-view prism has no auxiliary point unless it is visibly printed, while a drawn altitude with a right-angle marker permits the canonical altitude foot M even when its letter is absent. The midpoint-binding template uses X only when midpoint evidence is visible. Never invent I or an angle in a plain three-view prism. A marked altitude foot is encoded by Collinear(AMB) and IsAltitudeOfTriangle(CM,CAB), not MeasureOfAngle(BCA). A hemisphere must have only Hemisphere(O) in image_cdl, using its actual normalized centre name; never also output Sphere(O) for that object. RadiusOfSphere and DiameterOfSphere remain valid attributes of the hemisphere. Hemisphere is a project extension, not a native Hilbert predicate. Do not invent a solving goal.";
    static string N(double value)=>value.ToString("0.##########",CultureInfo.InvariantCulture);
    static bool Same(V a,V b)=>(a-b).Norm<1e-7;
    static string? Rhs(Scene scene,string attribute)=>scene.Clauses.FirstOrDefault(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({attribute},"))?.Text[($"Equal({attribute},").Length..^1];
    static void Drop(Scene scene,Measure m)
    {
        scene.Measures.RemoveAll(x=>x.Attribute==m.Attribute);
        scene.Clauses.RemoveAll(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({m.Attribute},"));
    }
    static bool NumericGiven(Scene scene,string attribute)=>scene.Clauses.Any(c=>c.Text.StartsWith($"Equal({attribute},")&&Regex.IsMatch(c.Text[($"Equal({attribute},").Length..^1],@"^-?\d+(\.\d+)?$"));
    public static bool ForceUnlabeled(string family,bool hasText)=>family is "two_cylinders" or "three_cylinders" || family=="altitude_prism"&&!hasText;
    public static bool LowHemisphereView(string family)=>family is "hemisphere" or "cone_hemisphere";

    public static TextExample Apply(TextExample example,string family,bool hasText)
    {
        var scene=example.Scene;
        if(scene.Repairs.Count>0)throw new InvalidDataException("Repair policy applied twice");
        if(scene.Solids.Any(s=>s.Type=="Hemisphere")&&Math.Abs(scene.ViewElevation)>18.01*Math.PI/180)
            throw new InvalidDataException("Hemisphere needs a shallow view for a clear cut boundary");
        // A quantity supplied verbatim in printed prose needs no competing
        // numeric label in the diagram. Keep its original text_cdl fact.
        foreach(var m in scene.Measures.ToArray())
        {
            var rhs=Rhs(scene,m.Attribute);
            if(rhs is not null&&scene.Clauses.Any(c=>c.Section=="text_cdl"&&c.Text==$"Equal({m.Attribute},{rhs})"))
            {Drop(scene,m);scene.Repairs.Add("prose_duplicate_removed:"+m.Attribute);}
        }
        // Shared geometry can carry both a literal and a variable expression.
        // Use one visible representation. Keep a symbolic form for explicit
        // variable questions; prefer a literal for diagram-only review tasks.
        foreach(var group in scene.Measures.GroupBy(m=>m.Attribute).Where(g=>g.Count()>1).ToArray())
        {
            var options=group.ToArray();bool variableQuestion=Regex.IsMatch(example.Request,@"\b[Ff]ind\s+[xyzrht]\b");
            var keep=variableQuestion?options.FirstOrDefault(m=>m.DisplayValue is not null):options.FirstOrDefault(m=>m.DisplayValue is null);
            keep??=options[0];
            var allRhs=scene.Clauses.Where(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({keep.Attribute},")).Select(c=>c.Text[($"Equal({keep.Attribute},").Length..^1]).ToArray();
            string rhs=keep.DisplayValue is null?N(keep.Value):allRhs.FirstOrDefault(s=>!Regex.IsMatch(s,@"^-?\d+(\.\d+)?$"))??throw new InvalidDataException("Missing expression binding");
            scene.Measures.RemoveAll(m=>m.Attribute==group.Key);scene.Measures.Add(keep);
            scene.Clauses.RemoveAll(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({group.Key},"));
            scene.Fact($"Equal({group.Key},{rhs})","visible_dimension");scene.Repairs.Add("one_representation_per_attribute:"+group.Key);
        }
        // Remove long computed dimensions only when their defining numeric
        // inputs are still supplied. Essential nonderived conditions survive.
        foreach(var m in scene.Measures.ToArray())
        {
            if(m.DisplayValue is not null||!Regex.IsMatch(m.PrintedValue,@"\.\d{3,}$"))continue;
            bool redundant=false;
            foreach(var solid in scene.Solids)
            {
                if(solid.Type=="Cone"&&m.Attribute==$"BusbarOfCone({string.Join(',',solid.Names)})")
                {
                    string c=solid.Names[0],p=solid.Names[1];
                    redundant=NumericGiven(scene,$"RadiusOfCircle({c})")&&NumericGiven(scene,$"HeightOfCone({c},{p})");
                    // The other end of a declared cylinder has the same radius.
                    redundant|=scene.Solids.Where(s=>s.Type=="Cylinder"&&s.Names.Contains(c)).Any(s=>s.Names.Any(n=>NumericGiven(scene,$"RadiusOfCircle({n})")))&&NumericGiven(scene,$"HeightOfCone({c},{p})");
                }
                if(solid.Type=="RegularQuadrangularPyramid"&&m.Attribute.StartsWith("LengthOfLine("))
                {
                    string vertices=solid.Names[0],apex=solid.Names[1];
                    bool baseKnown=Enumerable.Range(0,4).Any(i=>NumericGiven(scene,$"LengthOfLine({vertices[i]}{vertices[(i+1)%4]})")||NumericGiven(scene,$"LengthOfLine({vertices[(i+1)%4]}{vertices[i]})"));
                    redundant=baseKnown&&NumericGiven(scene,$"HeightOfQuadrangularPyramid({vertices},{apex})");
                }
                if(redundant)break;
            }
            if(redundant){Drop(scene,m);scene.Repairs.Add("redundant_long_derived_dimension_removed:"+m.Attribute);}
        }
        if(family is "multi_variable_cuboid" or "space_angle_cuboid")
        foreach(var box in scene.Solids.Where(s=>s.Type=="Cuboid"))
        {
            string v=box.Names[0];
            double X(V p)=>p.X*Math.Cos(scene.ViewYaw)-p.Y*Math.Sin(scene.ViewYaw);
            double Y(V p)=>-(p.Z*Math.Cos(scene.ViewElevation)+(p.X*Math.Sin(scene.ViewYaw)+p.Y*Math.Cos(scene.ViewYaw))*Math.Sin(scene.ViewElevation));
            (int,int)[][] axes=[[(0,1),(3,2),(4,5),(7,6)],[(0,3),(1,2),(4,7),(5,6)],[(0,4),(1,5),(2,6),(3,7)]];
            foreach(var m in scene.Measures.Where(m=>Regex.IsMatch(m.Attribute,@"^LengthOfLine\([A-Z]{2}\)$")).ToArray())
            {
                string edge=m.Attribute[13..^1];int axis=Array.FindIndex(axes,g=>g.Any(e=>edge==string.Concat(v[e.Item1],v[e.Item2])||edge==string.Concat(v[e.Item2],v[e.Item1])));
                if(axis<0)continue;
                var chosen=axis==2?axes[axis].OrderBy(e=>(X(scene.P(v[e.Item1].ToString()))+X(scene.P(v[e.Item2].ToString())))/2).First():axes[axis].OrderByDescending(e=>(Y(scene.P(v[e.Item1].ToString()))+Y(scene.P(v[e.Item2].ToString())))/2).First();
                string a=v[chosen.Item1].ToString(),b=v[chosen.Item2].ToString(),attr=$"LengthOfLine({a}{b})";
                if(attr==m.Attribute)continue;
                if(Math.Abs((scene.P(a)-scene.P(b)).Norm-(m.To-m.From).Norm)>1e-6)throw new InvalidDataException("Cuboid edge class is not equal length");
                string rhs=Rhs(scene,m.Attribute)??throw new InvalidDataException("Unbound cuboid dimension");
                Drop(scene,m);scene.Measures.Add(m with{Attribute=attr,From=scene.P(a),To=scene.P(b)});scene.Fact($"Equal({attr},{rhs})","visible_dimension");
                scene.Repairs.Add("dimension_relocated_to_outer_equal_cuboid_edge:"+m.Attribute+"->"+attr);
            }
        }
        // A full span with a named point inside cannot be distinguished from
        // either subspan by distance. Display its actual subspans instead.
        var pendingSpans=new Queue<Measure>(scene.Measures);int splitCount=0;
        while(pendingSpans.TryDequeue(out var m))
        {
            if(!scene.Measures.Contains(m))continue;
            var match=Regex.Match(m.Attribute,@"^LengthOfLine\(([A-Z])([A-Z])\)$");
            if(!match.Success)continue;
            V delta=m.To-m.From;double norm2=delta.Norm*delta.Norm;if(norm2<1e-9)continue;
            var interior=scene.Points.Select(p=>new{Point=p,T=((p.Position-m.From).X*delta.X+(p.Position-m.From).Y*delta.Y+(p.Position-m.From).Z*delta.Z)/norm2})
                .Where(p=>p.T>.02&&p.T<.98&&(p.Point.Position-(m.From+delta*p.T)).Norm<1e-7).OrderBy(p=>Math.Abs(p.T-.5)).FirstOrDefault();
            if(interior is null)continue;
            if(hasText)
            {
                string rhs=Rhs(scene,m.Attribute)??throw new InvalidDataException("Unbound full-span condition");
                string sentence=$"The length of segment {match.Groups[1].Value}{match.Groups[2].Value} is {m.PrintedValue} cm.";
                Drop(scene,m);scene.Clauses.Add(new("text_cdl",$"Equal({m.Attribute},{rhs})","visible_embedded_prose",[$"prose:{example.GivenProse.Length}"]));
                example=example with{GivenProse=example.GivenProse.Append(sentence).ToArray()};scene.Repairs.Add("full_span_moved_to_prose:"+m.Attribute);continue;
            }
            if(m.DisplayValue is not null)throw new InvalidDataException("Symbolic full span contains an interior named point; resample condition: "+m.Attribute);
            if(++splitCount>64)throw new InvalidDataException("Too many nested dimension subspans");
            string a=match.Groups[1].Value,b=match.Groups[2].Value,c=interior.Point.Name;
            Drop(scene,m);scene.Length(a,c);
            if(Math.Abs((m.From-interior.Point.Position).Norm-(m.To-interior.Point.Position).Norm)<1e-7
                &&(family is "altitude_prism" or "sphere_section"||scene.Clauses.Any(x=>x.Text==$"IsMidpointOfLine({c},{a}{b})"||x.Text==$"IsMidpointOfLine({c},{b}{a})")))
                scene.Fact($"IsMidpointOfLine({c},{a}{b})","canonical_auxiliary_point_convention");
            else scene.Length(c,b);
            scene.Repairs.Add("full_span_replaced_by_subspans:"+a+b+":"+c);
            foreach(var child in scene.Measures.Where(x=>x.Attribute==$"LengthOfLine({a}{c})"||x.Attribute==$"LengthOfLine({c}{b})"))pendingSpans.Enqueue(child);
        }
        // For a hemisphere, a single centre-to-rim radius is less ambiguous
        // than a diameter crossing a named centre. Update the target together
        // with the drawing; do not silently halve the number only on the image.
        foreach(var solid in scene.Solids.Where(s=>s.Type=="Hemisphere"))
        foreach(var m in scene.Measures.Where(m=>m.Attribute==$"DiameterOfSphere({solid.Names[0]})").ToArray())
        {
            string rhs=Rhs(scene,m.Attribute)??throw new InvalidDataException("Hemisphere dimension has no binding");
            string display;string newRhs;var power=Regex.Match(rhs,@"^Pow\(([xyzrht]),2\)$");
            bool isolatedPower=power.Success&&!scene.Clauses.Where(c=>!c.Text.StartsWith($"Equal({m.Attribute},")).Any(c=>Regex.IsMatch(c.Text,@"\b"+power.Groups[1].Value+@"\b"))&&!Regex.IsMatch(example.Request,@"\b[Ff]ind\s+"+power.Groups[1].Value+@"\b");
            if(m.DisplayValue is null){newRhs=N(solid.Parameters[0]);display=newRhs;}
            else if(isolatedPower){newRhs=rhs;display=m.PrintedValue;example.Variables[power.Groups[1].Value]=Math.Sqrt(solid.Parameters[0]);}
            else{newRhs=$"Div({rhs},2)";display=$"({m.PrintedValue})/2";}
            scene.Strokes.RemoveAll(s=>s.Points.Length==2&&((Same(s.Points[0],m.From)&&Same(s.Points[1],m.To))||(Same(s.Points[1],m.From)&&Same(s.Points[0],m.To))));
            Drop(scene,m);string attr=$"RadiusOfSphere({solid.Names[0]})";
            scene.Line(solid.Origin,m.To,true);scene.Measures.Add(new(attr,solid.Parameters[0],solid.Origin,m.To,"",20,m.DisplayValue is null?null:display));
            scene.Fact($"Equal({attr},{newRhs})","visible_dimension");scene.Repairs.Add("hemisphere_diameter_replaced_by_radius:"+solid.Names[0]);
        }
        // Plane IDs stay in CDL, derived deterministically later. Use actual
        // vertex strings in printed relations and prose rather than pi labels.
        var planes=PlaneConfigurations.Is(scene)?new Dictionary<string,string>():scene.Planes.ToDictionary(p=>p.Name,p=>p.Vertices);
        string FaceNames(string s)=>Regex.Replace(s,@"\b[A-Z]\b",m=>planes.GetValueOrDefault(m.Value,m.Value));
        for(int i=0;i<scene.Texts.Count;i++)if(scene.Texts[i].Kind=="relation_symbol")scene.Texts[i]=scene.Texts[i] with{Text=FaceNames(scene.Texts[i].Text)};
        if(!PlaneConfigurations.Is(scene))scene.Texts.RemoveAll(t=>t.Kind=="plane_name");
        if(NaturalPolicy.Unlabeled&&family=="altitude_prism")
        {
            scene.Texts.RemoveAll(t=>t.Kind=="relation_symbol");
            for(int i=0;i<scene.Clauses.Count;i++)if(scene.Clauses[i].Text.StartsWith("ParallelBetweenLine("))scene.Clauses[i]=scene.Clauses[i] with{Evidence="canonical_trapezoidal_base_convention",DrawIds=[]};
        }
        if(planes.Count>0)scene.Repairs.Add("hidden_plane_ids_with_vertex_relation_labels");
        var expressions=scene.Measures.Where(m=>m.DisplayValue is not null).ToDictionary(m=>m.Attribute,m=>Rhs(scene,m.Attribute)??throw new InvalidDataException("Unbound repaired expression"));
        foreach(var solid in scene.Solids.Where(s=>s.Type=="Hemisphere"))
        {
            scene.Fact($"Hemisphere({solid.Names[0]})","visible_half_solid_project_extension");
            scene.Clauses.RemoveAll(c=>c.Text==$"Sphere({solid.Names[0]})");
            scene.Repairs.Add("explicit_hemisphere_type:"+solid.Names[0]);
        }
        string active=string.Join(' ',scene.Clauses.Select(c=>c.Text));
        var variables=example.Variables.Where(p=>Regex.IsMatch(active,@"\b"+Regex.Escape(p.Key)+@"\b")).ToDictionary(p=>p.Key,p=>p.Value);
        scene.Repairs.Add("reviewed-v9-policy-applied");
        return example with{GivenProse=example.GivenProse.Select(FaceNames).ToArray(),Request=FaceNames(example.Request),QuantityExpressions=expressions,Variables=variables};
    }

    public static void AssignHiddenPlaneNames(Scene scene,Dictionary<string,string> names,Dictionary<string,string> display)
    {
        if(PlaneConfigurations.Is(scene))return; // Printed plane letters are authoritative.
        var used=scene.Points.Select(p=>names.GetValueOrDefault(p.Name,p.Name)).Concat(scene.Circles.Select(c=>names.GetValueOrDefault(c.Name,c.Name))).ToHashSet();
        var free="UVWXYZABCDEFGHIJKLMNOPQRST".Select(c=>c.ToString()).Where(n=>!used.Contains(n)).ToArray();
        var planes=scene.Planes.OrderBy(p=>string.Concat(Scene.Rename(p.Vertices,names).Order())).ToArray();
        if(free.Length<planes.Length)throw new InvalidDataException("Insufficient unused deterministic plane identifiers");
        for(int i=0;i<planes.Length;i++){names[planes[i].Name]=free[i];display[planes[i].Name]=free[i];}
    }
}
