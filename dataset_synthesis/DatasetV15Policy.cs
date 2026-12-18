using HilbertAligned;
using HilbertText;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HilbertFull;

public static class DatasetV15Policy
{
    public static readonly HashSet<string> Focused=FocusedV13.Families.Concat(["stepped_prism"]).ToHashSet();
    public static readonly HashSet<string> Composition=[
        "two_cylinders","three_cylinders","cone_cylinder","cone_hemisphere","cylinder_sphere","cuboid_cylinder_hole","cube_sphere","cuboid_sphere",
        "offset_cylinders","cone_cylinder_sphere","paired_cuboids","cuboid_two_cylinders","triple_cubes","stepped_prism","spherical_cavity",
        "multi_cuboids","two_cuboids_cylinder","stepped_two_cuboids","tee_two_cuboids","roof_prisms","water_pour","water_reorientation",
        "water_two_tanks","liquid_cones","cone_total_height","cone_in_cylinder","two_spheres_cylinder","cylinder_hemisphere","two_hemispheres","hollow_pipe",FocusedV13.CuboidInvertedPyramidFamily
    ];
    public static readonly string Instruction = ReadInstruction();

    static string ReadInstruction()
    {
        using var stream = typeof(DatasetV15Policy).Assembly.GetManifestResourceStream("SolidGeoCDL.ParsePrompt")
            ?? throw new InvalidOperationException("Missing SolidGeoCDL parsing instruction");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd('\r', '\n');
    }

    public static bool AllowsLanguage(string f)=>f!="intersecting_planes"&&(!Focused.Contains(f)||FocusedV13.AllowsLanguage(f));
    public static bool RequiresLanguage(string f)=>BlockInventories.Families.Contains(f)||FocusedV13.NeedsLanguage(f)||f=="spherical_cavity"||f.StartsWith("process_")||
        ThreeViews.IsFamily(f)||f.StartsWith("given_")||f is "formula_cylinder_sphere" or "long_conditions" or "frustum_net";
    public static int Weight(string f)=>PlaneConfigurations.IsFamily(f)?3:Focused.Contains(f)||HilbertReviewedV11.Program.DatasetFamilies.Contains(f)||NaturalPolicy.Eligible.Contains(f)?2:1;

    public static Family[] Schedule(Family[] catalog,int count,string split,int seed)
    {
        var rng=new Random(seed);
        var original=catalog.Where(f=>f.Id is not ("three_quarter_cylinder" or "symbol_volume_cylinder")).ToArray();
        var pool=original.SelectMany(f=>Enumerable.Repeat(f,Weight(f.Id))).ToArray();
        if(split!="train"||count<catalog.Length){var all=catalog.SelectMany(f=>Enumerable.Repeat(f,Weight(f.Id))).ToArray();return Enumerable.Range(0,count).Select(i=>all[i%all.Length]).ToArray();}
        int focusedCount=(int)Math.Round(count/3.0,MidpointRounding.AwayFromZero),generalCount=count-focusedCount;
        var result=Enumerable.Range(0,generalCount).Select(i=>pool[i%pool.Length]).ToList();
        var allocations=new Dictionary<string,int>{
            ["water_pour"]=125,["water_reorientation"]=125,["water_two_tanks"]=125,["liquid_cones"]=125,
            ["cone_slant_only"]=50,["sphere_diameter"]=50,["edge_dimension_cylinder"]=50,["oblique_chord_cylinder"]=50,
            ["two_cuboids_cylinder"]=50,["cuboid_cylinder_hole"]=75,["three_view_cylinder"]=50,["three_view_cone"]=50,["three_view_cone_cylinder"]=50,
            ["roof_prisms"]=75,["stepped_two_cuboids"]=50,["tee_two_cuboids"]=50,["square_pyramid_unknown_height"]=50,
            ["three_quarter_cylinder"]=50,["partial_cylinder"]=50,["symbol_volume_cylinder"]=50,
            ["cube_assembly"]=30,["mixed_block_assembly"]=30,["frustum_outline"]=70,["frustum_dimensions"]=50,["half_cylinder_diameter"]=100,["half_cylinder_radius"]=50,
            ["sphere_measure_pair"]=70,["symbol_height_cylinder"]=75,["named_box_diagonal"]=75,["three_cylinders_radial_dimension"]=100,
            ["triangular_prism_altitude"]=75,["coplanar_segments"]=50,["cylinders_before_after"]=25};
        int allocationTotal=allocations.Values.Sum();
        var scaled=allocations.ToDictionary(p=>p.Key,p=>(int)((long)p.Value*focusedCount/allocationTotal));
        int remainder=focusedCount-scaled.Values.Sum();
        foreach(string family in allocations.Keys.OrderByDescending(f=>(long)allocations[f]*focusedCount%allocationTotal).ThenBy(f=>f,StringComparer.Ordinal).Take(remainder))scaled[family]++;
        foreach(var (family,n) in scaled)result.AddRange(Enumerable.Repeat(catalog.Single(f=>f.Id==family),n));
        if(result.Count!=count||catalog.Any(f=>!result.Any(x=>x.Id==f.Id)))throw new InvalidDataException("Repair allocation or coverage mismatch");
        return result.OrderBy(_=>rng.Next()).ToArray();
    }
    public static bool[] ReviewLanguage(string[] families)
    {
        var schedule=Enumerable.Range(0,families.Length*4).Select(i=>RequiresLanguage(families[i/4])).ToArray();
        int wanted=(int)Math.Round(schedule.Length*.3),left=wanted-schedule.Count(x=>x);
        if(left<0)throw new InvalidDataException("Required review prose exceeds quota");
        foreach(int k in Enumerable.Range(0,4))foreach(int fi in Enumerable.Range(0,families.Length)){
            int i=fi*4+k;if(left>0&&!schedule[i]&&AllowsLanguage(families[fi])&&!(families[fi]=="two_spheres_cylinder"&&k%2==0)){schedule[i]=true;left--;}
        }
        if(left!=0)throw new InvalidDataException("No review prose slots");
        int connected=Array.IndexOf(families,"two_cuboids_cylinder");
        if(connected>=0&&schedule[connected*4]&&!schedule[connected*4+2]){schedule[connected*4]=false;schedule[connected*4+2]=true;}
        return schedule;
    }

    // Deliberately conservative grouping: ignore labels, camera, placement, and
    // partial-solid qualifiers. Equal parent-solid parameter profiles may occur
    // only once in the release, so annotation/camera variants cannot cross splits.
    public static string ParameterSignature(object payload)
    {
        var p=JsonSerializer.SerializeToElement(payload,HilbertText.Program.Json);
        if(p.GetProperty("schema").GetString()=="block_inventory_v16")return p.GetProperty("physical_profile").GetString()!;
        var parts=new List<string>();
        if(p.GetProperty("schema").GetString()=="process"){
            foreach(var item in p.GetProperty("sample").GetProperty("parts_for_audit_only").EnumerateArray()){
                var values=new List<double>();
                foreach(string key in new[]{"radius","height","width","angle_degrees"})
                    if(item.TryGetProperty(key,out var x)&&x.ValueKind==JsonValueKind.Number)values.Add(x.GetDouble());
                parts.Add(item.GetProperty("kind").GetString()+"|"+string.Join(',',values.Select(Number)));
            }
        }else{
            var focused=p.GetProperty("schema").GetString()=="focused_v15";
            var reviewed=p.GetProperty("schema").GetString()=="reviewed_v11";
            var geometries=p.GetProperty(focused||reviewed?"geometry_audit_only":"solids_for_audit_only");
            var points=new Dictionary<string,double[]>();
            if(focused)
                foreach(var item in p.GetProperty("points_audit_only").EnumerateObject())points[item.Name]=Vec(item.Value);
            else if(!reviewed)
                foreach(var item in p.GetProperty("coordinates_for_audit_only").EnumerateArray())points[item.GetProperty("name").GetString()!]=Vec(item.GetProperty("position"));
            foreach(var geom in geometries.EnumerateArray()){
                string kind=geom.GetProperty(focused||reviewed?"kind":"type").GetString()!;
                if(kind is "BoxNet" or "TriNet" or "PyramidNet")continue;
                var values=geom.GetProperty("parameters").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
                if(kind=="Cube"){kind="Cuboid";values=[values[0],values[0],values[0]];}
                if(kind=="Cuboid")Array.Sort(values);
                if(kind is "HalfCylinder" or "QuarterCylinder")kind="Cylinder";
                if(kind=="HalfCone")kind="Cone";
                if(kind=="Hemisphere")kind="Sphere";
                if(kind=="RegularQuadrangularPyramid")kind="SquarePyramid";
                string suffix="";
                if(kind.Contains("Prism")||kind=="GeneralPyramid"){
                    var local=new Dictionary<string,double[]>(points);
                    if((focused||reviewed)&&geom.TryGetProperty("points",out var gp)&&gp.ValueKind==JsonValueKind.Object)
                        foreach(var item in gp.EnumerateObject())local[item.Name]=Vec(item.Value);
                    var selected=geom.GetProperty("names").EnumerateArray().SelectMany(x=>x.GetString()!).Select(c=>c.ToString())
                        .Distinct().Where(local.ContainsKey).Select(n=>local[n]).ToArray();
                    var distances=new List<double>();
                    for(int i=0;i<selected.Length;i++)for(int j=0;j<i;j++)distances.Add(Distance(selected[i],selected[j]));
                    distances.Sort();suffix="|"+string.Join(',',distances.Select(Number));
                }
                parts.Add(kind+"|"+string.Join(',',values.Select(Number))+suffix);
            }
            if(parts.Count==0){
                var q=points.Values.ToArray();var distances=new List<double>();
                for(int i=0;i<q.Length;i++)for(int j=0;j<i;j++)distances.Add(Distance(q[i],q[j]));
                distances.Sort();parts.Add("point_configuration|"+string.Join(',',distances.Select(Number)));
            }
        }
        parts.Sort(StringComparer.Ordinal);
        return string.Join(';',parts);
    }
    static double[] Vec(JsonElement v)=>new[]{"x","y","z"}.Select(k=>v.GetProperty(k).GetDouble()).ToArray();
    static double Distance(double[] a,double[] b)=>Math.Sqrt(a.Zip(b,(x,y)=>(x-y)*(x-y)).Sum());
    static string Number(double x)=>Math.Round(x,6).ToString("0.######",CultureInfo.InvariantCulture);

    public static void CheckStructure(Dictionary<string,string[]> target)
    {
        PolyhedralTopology.CheckTarget(target);
    }
}
