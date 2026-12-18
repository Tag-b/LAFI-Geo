using System.Text.RegularExpressions;
using HilbertText;

namespace HilbertFull;

public static class RepairContract
{
    public const string SchemaVersion="taskgeocdl-standalone-partial-solids-14";
    public const string ExtraInstruction=" V15 face contract: record every planar polyhedral face with closed Shape boundaries; do not repeat generic Polygon. Reuse a point identifier for an actual shared polyhedral vertex within one view; projection overlap alone is insufficient, and different state/view frames stay distinct. Never repeat a vertex inside a face. Use native Hilbert scalar notation for dimensional givens: Equal(attribute,value) or Equal(attribute,h). Keep printed units in the image and audit metadata only; never emit Quantity or unit tokens in CDL. All dimensional givens within one synthetic sample share one base unit, with its square/cube for areas/volumes. Any single lowercase letter is a legal scalar; preserve c and map printed L to l. Angles remain degrees. LiquidLevelRise(A,B,C,D) identifies bottom, old surface, new surface, rim and the four supporting cylinder regions. LiquidInCuboid(liquid,container) and LiquidInCone(liquidBase,apex,containerBase,apex) explicitly identify liquid roles. ReorientedCuboid is a prose condition linking container frames, not four independent tanks. RemovedCylinderFromCuboid(cuboid,base,top) marks a cylindrical hole; no radius/diameter is supplied unless marked. ThreeQuarterCylinder retains 270 degrees after removing a quadrant, while QuarterCylinder retains only 90 degrees. Full geometry for a partial solid is implicit, never another entity declaration. Keep only necessary cross-entity constraints; do not enumerate intrinsic equal edges already implied by Cuboid/Cube or midpoint declarations. A printed request is never a given or an Answer equation. Preserve every visible symbolic h/r/x/c/z dimension and bind it to the marked span. Visible point names take priority over all canonical conventions: arrange solid parameters by actual edge correspondence, never alphabetically. Do not infer equality from coplanarity, colour, or projected length. Keep each fact only once across text_cdl and image_cdl. ConicalFrustum(O,P) is one right circular frustum, with larger base O and smaller base P; HeightOfFrustum is its perpendicular axial height. FrustumFromCones(O,P,Q) identifies two auxiliary common-apex support cones whose difference is this frustum, not additional components. Use CubeAssembly(U),Equal(NumberOfCubes(U),n) for cube-only supported stacks. Mixed blocks use BlockAssembly(U),Equal(NumberOfCubes(U),n),Equal(NumberOfCuboids(U),m); cuboids here exclude cubes so members are not counted twice. An assembly inventory is not a complete arrangement or surface-area description.";

    public const string VertexInstruction=" For a labelled Cube/Cuboid, parameters 1-4 form one face boundary and 5-8 form the opposite boundary, with paired edges 1-5,2-6,3-7,4-8. Preserve the pictured letters. For HGFEDCBA the paired edges are HD,GC,FB,EA and the six boundaries are HGFE,DCBA,HGCD,GFBC,FEAB,EHDA. Rotating or reversing both boundaries together is equivalent; sorting letters or reversing just one boundary changes the solid. Every box has eight distinct vertices. Apply corresponding boundary order to all prism bases and actual apex adjacency to pyramid faces. No repeated vertices, open faces or omitted faces.";
    static string Cycle(string s)=>PolyhedralTopology.Cycle(s);
    static string Edge(string e)=>new(e.Order().ToArray());
    // Transitional inputs may still contain the old wrapper. Keep scalar expressions intact.
    public static string NativeScalars(string clause)
    {
        while(clause.Contains("Quantity(",StringComparison.Ordinal)){
            int begin=clause.LastIndexOf("Quantity(",StringComparison.Ordinal),depth=0,comma=-1,end=-1;
            for(int i=begin+9;i<clause.Length;i++){
                if(clause[i]=='(')depth++;
                else if(clause[i]==')'){if(depth==0){end=i;break;}depth--;}
                else if(clause[i]==','&&depth==0)comma=i;
            }
            if(comma<0||end<0)throw new InvalidDataException("Invalid transitional quantity");
            clause=clause[..begin]+clause[(begin+9)..comma]+clause[(end+1)..];
        }
        return clause;
    }
    public static Dictionary<string,string[]> Target(Dictionary<string,string[]> input)
    {
        var target=StandalonePartialSolids(StandaloneHemispheres(input)).ToDictionary(x=>x.Key,x=>x.Value.ToList());
        PolyhedralTopology.CheckTarget(target.ToDictionary(x=>x.Key,x=>x.Value.ToArray()));
        var boundaries=new HashSet<string>();var seen=new HashSet<string>();
        target["construction_cdl"]=target["construction_cdl"].Where(c=>{
            var m=Regex.Match(c,@"^Shape\(([A-Z,]+)\)$");if(!m.Success)return seen.Add(c);
            var edges=m.Groups[1].Value.Split(',');if(edges.Length<3)return seen.Add(c);
            string vertices=new(edges.Select(e=>e[0]).ToArray());
            if(vertices.Distinct().Count()!=vertices.Length||edges.Any(e=>e.Length!=2||e[0]==e[1])||edges.Where((e,i)=>e[1]!=edges[(i+1)%edges.Length][0]).Any())throw new InvalidDataException("Invalid face cycle");
            string key=Cycle(vertices);boundaries.Add(key);return seen.Add("face:"+key);
        }).ToList();
        var parent=new Dictionary<string,string>();
        string Find(string x){if(!parent.ContainsKey(x))parent[x]=x;return parent[x]==x?x:parent[x]=Find(parent[x]);}
        void Union(string a,string b)=>parent[Find(Edge(a))]=Find(Edge(b));
        foreach(string c in target.Values.SelectMany(x=>x)){
            var m=Regex.Match(c,@"^(Cuboid|Cube)\(([A-Z]{8})\)$");
            if(m.Success){string v=m.Groups[2].Value;int[][][] axes=[[[0,1],[3,2],[4,5],[7,6]],[[0,3],[1,2],[4,7],[5,6]],[[0,4],[1,5],[2,6],[3,7]]];
                var groups=axes.Select(a=>a.Select(e=>$"{v[e[0]]}{v[e[1]]}").ToArray()).ToArray();
                if(m.Groups[1].Value=="Cube")groups=[groups.SelectMany(x=>x).ToArray()];
                foreach(var group in groups)foreach(string e in group.Skip(1))Union(group[0],e);
            }
            var mid=Regex.Match(c,@"^IsMidpointOfLine\(([A-Z]),([A-Z])([A-Z])\)$");
            if(mid.Success)Union(mid.Groups[2].Value+mid.Groups[1].Value,mid.Groups[1].Value+mid.Groups[3].Value);
        }
        // Preserve the existing source priority before reducing equality chains.
        // Otherwise a duplicate prose edge could consume the pictured relation.
        var pictured=target["image_cdl"].Select(NativeScalars).ToHashSet();
        target["text_cdl"]=target["text_cdl"].Where(c=>!pictured.Contains(NativeScalars(c))).ToList();
        foreach(string section in new[]{"text_cdl","image_cdl"}){
            var clauses=new List<string>();
            foreach(string raw in target[section]){
                string c=NativeScalars(raw);
                var p=Regex.Match(c,@"^Polygon\(([A-Z]+)\)$");
                if(p.Success){if(!boundaries.Contains(Cycle(p.Groups[1].Value)))throw new InvalidDataException("Polygon has no Shape");continue;}
                var eq=Regex.Match(c,@"^Equal\(LengthOfLine\(([A-Z]{2})\),LengthOfLine\(([A-Z]{2})\)\)$");
                if(eq.Success){
                    string a=eq.Groups[1].Value,b=eq.Groups[2].Value;
                    if(Find(Edge(a))==Find(Edge(b)))continue;
                    Union(a,b);
                }
                if(c.Contains("Answer")||c.Contains("Half("))throw new InvalidDataException("Solving goal leaked into target");
                if(!clauses.Contains(c))clauses.Add(c);
            }
            target[section]=clauses;
        }
        // Diagram facts already present in both sources are stored once.
        // Numeric source transfer is performed with the drawing by RepairPolicy.
        var diagram=target["image_cdl"].ToHashSet();
        target["text_cdl"]=target["text_cdl"].Where(c=>!diagram.Contains(c)).ToList();
        return target.ToDictionary(p=>p.Key,p=>p.Value.ToArray());
    }

    public static Dictionary<string,string[]> StandaloneHemispheres(Dictionary<string,string[]> input)
    {
        string Compact(string c)=>Regex.Replace(c,@"\s+","");
        var halves=input.Values.SelectMany(x=>x).Select(c=>Regex.Match(Compact(c),@"^Hemisphere\(([A-Z])\)$"))
            .Where(m=>m.Success).Select(m=>m.Groups[1].Value).ToHashSet();
        var parents=halves.Select(n=>$"Sphere({n})").ToHashSet();
        return input.ToDictionary(p=>p.Key,p=>p.Value.Where(c=>!parents.Contains(Compact(c))).ToArray());
    }

    public static Dictionary<string,string[]> StandalonePartialSolids(Dictionary<string,string[]> input)
    {
        string Compact(string c)=>Regex.Replace(c,@"\s+","");
        var parents=new HashSet<string>();
        foreach(string clause in input["image_cdl"]){
            var m=Regex.Match(Compact(clause),@"^(HalfCylinder|QuarterCylinder|ThreeQuarterCylinder|HalfCone)\(([A-Z]),([A-Z])\)$");
            if(!m.Success)continue;
            string parent=m.Groups[1].Value=="HalfCone"?"Cone":"Cylinder",a=m.Groups[2].Value,b=m.Groups[3].Value;
            parents.Add($"{parent}({a},{b})");
            if(parent=="Cylinder")parents.Add($"{parent}({b},{a})");
        }
        return input.ToDictionary(p=>p.Key,p=>p.Value.Where(c=>!parents.Contains(Compact(c))).ToArray());
    }
}
