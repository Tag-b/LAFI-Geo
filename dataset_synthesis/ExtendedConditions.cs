using HilbertAligned;
using HilbertText;
using System.Globalization;

namespace HilbertFull;

public record Binding(string Attribute,string Expression,string Display,double Value,string Source);
public record FullExample(TextExample Example,List<Binding> Bindings,string Profile);

public static class ExtendedConditions
{
    public static string N(double x)=>x.ToString("0.##########",CultureInfo.InvariantCulture);
    public static FullExample Apply(Scene s,string family,Random rng,bool visual,int conditionCount,bool empty)
    {
        TextConditions.ResetVariables(s);
        var variables=new Dictionary<string,double>();var expressions=new Dictionary<string,string>();var bindings=new List<Binding>();
        var prose=new List<string>();string profile="dimensions";
        void Given(string sentence,string clause)
        {
            if(s.Clauses.Any(c=>c.Section=="text_cdl"&&c.Text==clause))return;
            s.Clauses.Add(new("text_cdl",clause,"visible_embedded_prose",[$"prose:{prose.Count}"]));prose.Add(sentence);
        }
        void Set(Measure m,string ast,string display)
        {
            int k=s.Measures.IndexOf(m);if(k<0)throw new InvalidDataException("Unknown measure");
            s.Measures[k]=m with{Prefix="",DisplayValue=display};
            int i=s.Clauses.FindIndex(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({m.Attribute},"));
            s.Clauses[i]=s.Clauses[i] with{Text=$"Equal({m.Attribute},{ast})"};
            expressions[m.Attribute]=ast;bindings.Add(new(m.Attribute,ast,display,m.Value,"diagram"));
        }
        void Quantity(string attr,double value,string unit)
        {
            string rhs=N(value),display=rhs;
            if(attr.StartsWith("PerimeterOfCircle")||attr.StartsWith("Lateralarea")||attr.Contains("AreaOfCircle"))
            { rhs=$"Mul({N(value/Math.PI)},pi)";display=N(value/Math.PI)+"π"; }
            string desc=Describe(attr);Given($"The {desc} is {display} {unit}.",$"Equal({attr},{rhs})");
            bindings.Add(new(attr,rhs,display,value,"prose"));
        }
        // Every extra family has a geometric implementation; text profiles are independent.
        if(family=="hollow_pipe"&&!empty)
            Given("The inner and outer cylinders have the same height.","Equal(HeightOfCylinder(A,B),HeightOfCylinder(C,D))");
        if(family=="cone_in_cylinder"&&!empty)
        {
            Given("The cone and cylinder have equal base radii.","Equal(RadiusOfCircle(A),RadiusOfCircle(C))");
            Given("Their perpendicular heights are equal.","Equal(HeightOfCylinder(A,B),HeightOfCone(C,D))");
        }
        if(family=="frustum_auxiliary"&&!empty)
        {
            Given("The height of the frustum is the difference of the two cone heights.",
                "Equal(Sub(HeightOfCone(O,P),HeightOfCone(Q,P)),LengthOfLine(OQ))");
            Given("The two cones are similar and share the same apex.",
                "Equal(Mul(RadiusOfCircle(Q),HeightOfCone(O,P)),Mul(RadiusOfCircle(O),HeightOfCone(Q,P)))");
        }
        if(family=="frustum_net"&&!empty)
        {
            Given("The outer arc is rolled into the larger base rim.","Equal(LengthOfArc(OAB),PerimeterOfCircle(P))");
            Given("The inner arc is rolled into the smaller base rim.","Equal(LengthOfArc(XCD),PerimeterOfCircle(Q))");
        }
        if(!empty&&family is "given_surface_cylinder" or "given_lateral_cylinder" or "given_lateral_cone" or "given_perimeter")
        {
            var solid=s.Solids[0];var ids=solid.Names;double r=solid.Parameters[0],h=solid.Parameters[1];profile=family;
            if(family=="given_surface_cylinder")
            {
                string sum=$"Add(Add(AreaOfCircle({ids[0]}),AreaOfCircle({ids[1]})),LateralareaOfCylinder({ids[0]},{ids[1]}))";
                string val=N(2*r*(r+h));Given($"The total surface area of the closed cylinder {string.Concat(ids)} is {val}π cm².",$"Equal({sum},Mul({val},pi))");
                bindings.Add(new(sum,$"Mul({val},pi)",val+"π",2*Math.PI*r*(r+h),"prose"));
            }
            if(family=="given_lateral_cone")Quantity($"LateralareaOfCone({ids[0]},{ids[1]})",Math.PI*r*Math.Sqrt(r*r+h*h),"cm²");
            if(family=="given_lateral_cylinder")Quantity($"LateralareaOfCylinder({ids[0]},{ids[1]})",2*Math.PI*r*h,"cm²");
            if(family=="given_perimeter")Quantity($"PerimeterOfCircle({ids[0]})",2*Math.PI*r,"cm");
        }
        if(!empty&&family=="formula_cylinder_sphere")
        {
            profile="given_formula";
            Given("The cylinder volume satisfies V = πh(4r² − h²)/4, where r is the sphere radius and h is the cylinder height.",
                "Equal(VolumeOfCylinder(P,Q),Mul(Div(1,4),Mul(pi,Mul(HeightOfCylinder(P,Q),Sub(Mul(4,Pow(RadiusOfSphere(O),2)),Pow(HeightOfCylinder(P,Q),2))))))");
        }
        bool symbolic=family is "multi_variable_cuboid" or "space_angle_cuboid" or "space_angle_pyramid" or "radical_prism" || rng.Next(100)<40;
        int take=family=="multi_variable_cuboid"?Math.Min(3,s.Measures.Count):Math.Min(symbolic?1:0,s.Measures.Count);
        var chosen=s.Measures.OrderBy(_=>rng.Next()).Take(take).ToList();
        if(family.StartsWith("space_angle"))chosen=s.Measures.Where(m=>m.Attribute.StartsWith("MeasureOfAngle")).ToList();
        string[] vars=["x","y","z","r","h","t"];
        foreach(var m in chosen)
        {
            string v=m.Attribute.StartsWith("MeasureOfAngle")?"t":vars[variables.Count%vars.Length];variables[v]=m.Value;
            int form=family=="radical_prism"?0:rng.Next(4);
            if(m.Attribute.StartsWith("MeasureOfAngle")) {Set(m,v,rng.Next(2)==0?v:"θ");if(s.Measures.First(x=>x.Attribute==m.Attribute).DisplayValue=="θ")s.Parameters["theta_maps_to_t"]=0;profile="unknown_angle";continue;}
            if(form==0)
            {
                // Choose a variable truth that makes the displayed expression exactly equal the measured quantity.
                int radicand=new[]{2,3,5}[rng.Next(3)];variables[v]=m.Value/Math.Sqrt(radicand);
                Set(m,$"Mul(Sqrt({radicand}),{v})",$"√{radicand}·{v}");profile="radical";
            }
            else if(form==1)
            {
                int denominator=rng.Next(2,6);variables[v]=m.Value*denominator;
                Set(m,$"Div({v},{denominator})",$"{v}/{denominator}");profile="fraction";
            }
            else if(form==2)
            { variables[v]=Math.Sqrt(m.Value);Set(m,$"Pow({v},2)",$"{v}²");profile="power"; }
            else Set(m,v,v);
        }
        // The variable audit truths are never extra givens; only printed expressions are targets.
        if(!empty)
        {
            int desired=family=="long_conditions"?rng.Next(6,9):Math.Max(conditionCount,prose.Count);
            var candidates=s.Measures.Where(m=>!expressions.ContainsKey(m.Attribute)).OrderBy(_=>rng.Next()).ToList();
            if(family=="long_conditions")
            {
                foreach(string edge in new[]{"AB","BC","CD","DA","AE","BF","CG","DH","AC","AG"})
                    if(!s.Measures.Any(m=>m.Attribute==$"LengthOfLine({edge})")){s.Edge(edge[0].ToString(),edge[1].ToString(),true);s.Construct($"Shape({edge},{edge[1]}{edge[0]})");s.Length(edge[0].ToString(),edge[1].ToString());}
                candidates=s.Measures.Where(m=>!expressions.ContainsKey(m.Attribute)).OrderBy(_=>rng.Next()).ToList();
            }
            if(SimpleNumbers.Enabled)candidates=candidates.Where(m=>SimpleNumbers.Short(N(m.Value))).ToList();
            foreach(var m in candidates)
            {
                if(prose.Count>=desired)break;
                string unit=m.Attribute.StartsWith("MeasureOfAngle")?"degrees":"cm";
                string[] forms=visual?[$"For this figure, the {Describe(m.Attribute)} measures {N(m.Value)} {unit}."]:
                    [$"The {Describe(m.Attribute)} is {N(m.Value)} {unit}.",$"The given {Describe(m.Attribute)} measures {N(m.Value)} {unit}.",$"{Cap(Describe(m.Attribute))}: {N(m.Value)} {unit}."];
                Given(forms[rng.Next(forms.Length)],$"Equal({m.Attribute},{N(m.Value)})");
                // Some conditions exist only in prose, others are stated in both sources.
                if(rng.Next(2)==0)
                {
                    s.Measures.Remove(m);s.Clauses.RemoveAll(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({m.Attribute},"));
                }
                bindings.Add(new(m.Attribute,N(m.Value),N(m.Value),m.Value,"prose"));
            }
        }
        string request=family switch{
            "hemisphere"=>"The diagram shows a hemisphere. Describe its given geometry.",
            "half_cone"=>"The cone is cut in half along its axis as shown. Describe the given geometry.",
            "hollow_pipe"=>"The diagram shows an open hollow cylindrical pipe.",
            "frustum" or "frustum_auxiliary"=>"The solid is a truncated cone; dashed extensions are auxiliary.",
            "cube_net" or "cuboid_net" or "triangular_prism_net" or "square_pyramid_net"=>"The plane sheet is a net of the solid beside it. Describe the given geometry.",
            "frustum_net"=>"The annular sector forms the lateral surface of the truncated cone. Describe the given geometry.",
            _=>rng.Next(2)==0?"Describe the given geometric configuration.":"Find the requested unknown quantity."};
        TextConditions.RebindEvidence(s);
        return new(new(s,"extended_"+profile,prose.ToArray(),request,variables,expressions),bindings,profile);
    }
    static string Cap(string s)=>char.ToUpperInvariant(s[0])+s[1..];
    public static string Describe(string attr)
    {
        string name=attr[..attr.IndexOf('(')],ids=attr[(attr.IndexOf('(')+1)..^1];
        return name switch{
            "LengthOfLine"=>"length of segment "+ids,"MeasureOfAngle"=>"measure of angle "+ids,
            "RadiusOfCircle"=>"radius of circle "+ids,"DiameterOfCircle"=>"diameter of circle "+ids,
            "RadiusOfSphere"=>"radius of sphere "+ids,"DiameterOfSphere"=>"diameter of sphere "+ids,
            "HeightOfCylinder"=>"height of cylinder "+ids.Replace(",",""),"HeightOfCone"=>"perpendicular height of cone "+ids.Replace(",",""),
            "BusbarOfCone"=>"slant height of cone "+ids.Replace(",",""),"PerimeterOfCircle"=>"circumference of circle "+ids,
            "LateralareaOfCone"=>"lateral area of cone "+ids.Replace(",",""),"LateralareaOfCylinder"=>"lateral area of cylinder "+ids.Replace(",",""),"SideLengthOfCube"=>"side length of cube "+ids,
            "HeightOfQuadrangularPyramid"=>"perpendicular height of pyramid "+ids,"HeightOfTriangularPrism"=>"height of prism "+ids,
            "HeightOfTriangle"=>"altitude in triangle "+ids,"HeightOfQuadrilateral"=>"height of quadrilateral "+ids,
            _=>throw new InvalidDataException("No natural-language description for "+attr)};
    }
}
