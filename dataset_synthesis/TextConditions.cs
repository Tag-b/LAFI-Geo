using System.Globalization;
using HilbertAligned;

namespace HilbertText;

public record TextExample(Scene Scene,string Mode,string[] GivenProse,string Request,Dictionary<string,double> Variables,Dictionary<string,string> QuantityExpressions)
{
    public string BaseMode {get;init;}="";
    public List<AdditionalGiven> AdditionalGivens {get;init;}=[];
}

public static class TextConditions
{
    public static string Num(double v)=>v.ToString("0.##########",CultureInfo.InvariantCulture);
    public static string Left(string clause)
    {
        int depth=0;
        for(int i=6;i<clause.Length;i++){if(clause[i]=='(')depth++;else if(clause[i]==')')depth--;else if(clause[i]==','&&depth==0)return clause[6..i];}
        throw new InvalidDataException("Malformed equality");
    }
    public static string[] Args(string attribute)=>attribute[(attribute.IndexOf('(')+1)..^1].Split(',');
    public static string Name(string attribute)=>attribute[..attribute.IndexOf('(')];
    public static void ResetVariables(Scene s)
    {
        for(int i=0;i<s.Measures.Count;i++)
        {
            var m=s.Measures[i];if(m.DisplayValue is null)continue;
            ReplaceImageEqual(s,m.Attribute,Num(m.Value));s.Measures[i]=m with{DisplayValue=null};
        }
    }
    private static void ReplaceImageEqual(Scene s,string attr,string rhs)
    {
        int i=s.Clauses.FindIndex(c=>c.Section=="image_cdl"&&c.Text.StartsWith($"Equal({attr},"));
        if(i<0)throw new InvalidDataException("Missing dimension clause: "+attr);
        s.Clauses[i]=s.Clauses[i] with{Text=$"Equal({attr},{rhs})"};
    }
    private static void Given(Scene s,string clause)=>s.Clauses.Add(new("text_cdl",clause,"visible_embedded_prose",["prose:0"]));
    public static TextExample Apply(Scene s,Random rng,bool visual,bool empty=false)
    {
        ResetVariables(s);
        var variables=new Dictionary<string,double>();var expressions=new Dictionary<string,string>();int phrase=rng.Next(3)+(visual?3:0);
        if(empty)
        {
            bool questionOnly=rng.Next(2)==0;
            return new(s,questionOnly?"question_only_empty_text":"diagram_only_empty_text",[],questionOnly?Question(s):"",variables,expressions);
        }
        if(s.Parameters.ContainsKey("three_view"))return MoveDimension(s,rng,phrase,variables,expressions) with{Mode="orthographic_prose_dimension"};
        // Plane/line relation diagrams also have a genuine given condition.
        if(s.Measures.Count==0)return MoveRelation(s,rng,phrase,variables,expressions);
        int roll=rng.Next(100);
        if(roll<20&&TryVolume(s,rng,phrase,variables,expressions,out var volume))return volume!;
        if(roll>=20&&roll<32&&TryArea(s,rng,phrase,variables,expressions,out var area))return area!;
        if(roll>=32&&roll<43)return Affine(s,rng,phrase,true,variables,expressions);
        if(roll>=43&&roll<54)return Affine(s,rng,phrase,false,variables,expressions);
        if(roll>=54&&roll<61&&TryEqualLengths(s,rng,phrase,variables,expressions,out var equality))return equality!;
        if(roll>=61&&roll<68&&s.Clauses.Any(c=>c.Evidence=="visible_relation_symbol"))return MoveRelation(s,rng,phrase,variables,expressions);
        return MoveDimension(s,rng,phrase,variables,expressions);
    }
    private static TextExample MoveDimension(Scene s,Random rng,int phrase,Dictionary<string,double> vars,Dictionary<string,string> expressions)
    {
        int k=rng.Next(s.Measures.Count);var m=s.Measures[k];string clause=$"Equal({m.Attribute},{Num(m.Value)})";
        int ci=s.Clauses.FindIndex(c=>c.Section=="image_cdl"&&c.Text==clause);
        if(ci<0)throw new InvalidDataException("Unbound prose dimension");
        s.Clauses.RemoveAt(ci);s.Measures.RemoveAt(k);Given(s,clause);
        string hint=m.Attribute.StartsWith("Radius")?"r":m.Attribute.StartsWith("Diameter")?"d":m.Attribute.StartsWith("Height")?"h":m.Attribute.StartsWith("Busbar")?"l":"";
        if(hint.Length>0&&!s.Parameters.ContainsKey("three_view"))s.Texts.Add(new(hint,(m.From+m.To)*.5,"math_label"));
        return new(s,"prose_dimension",[Sentence(Description(m.Attribute),Num(m.Value),"cm",phrase)],Question(s),vars,expressions);
    }
    private static TextExample MoveRelation(Scene s,Random rng,int phrase,Dictionary<string,double> vars,Dictionary<string,string> expressions)
    {
        var candidates=s.Clauses.Where(c=>c.Section=="image_cdl"&&c.Evidence=="visible_relation_symbol").ToArray();
        if(candidates.Length==0)return MoveDimension(s,rng,phrase,vars,expressions);
        var chosen=candidates[rng.Next(candidates.Length)];int index=s.Clauses.IndexOf(chosen);s.Clauses.RemoveAt(index);
        string glyph=Glyph(chosen.Text);int ti=s.Texts.FindIndex(t=>t.Kind=="relation_symbol"&&t.Text==glyph);
        if(ti<0)throw new InvalidDataException("Unbound relation glyph");s.Texts.RemoveAt(ti);Given(s,chosen.Text);
        string[] a=Args(chosen.Text);string name=Name(chosen.Text);string relation=name.StartsWith("Parallel")?"parallel":"perpendicular";
        string prose=name.EndsWith("LineAndPlane")?$"Line {a[0]} is {relation} to plane {a[1]}.":name.EndsWith("Plane")?$"Plane {a[0]} is {relation} to plane {a[1]}.":$"Line {a[0]} is {relation} to line {a[1]}.";
        if(phrase>=3)prose=name.EndsWith("LineAndPlane")?$"The line {a[0]} and plane {a[1]} are {relation}.":name.EndsWith("Plane")?$"The planes {a[0]} and {a[1]} are {relation}.":$"The lines {a[0]} and {a[1]} are {relation}.";
        return new(s,"prose_spatial_relation",[prose],"Describe the geometric configuration shown.",vars,expressions);
    }
    private static TextExample Affine(Scene s,Random rng,int phrase,bool inDiagram,Dictionary<string,double> vars,Dictionary<string,string> expressions)
    {
        int k=rng.Next(s.Measures.Count);var m=s.Measures[k];double x=rng.Next(2,7);int coefficient=rng.Next(1,4);double constant=m.Value-coefficient*x;
        vars["x"]=x;
        string mul=$"Mul({coefficient},x)",expr=constant>=0?$"Add({mul},{Num(constant)})":$"Sub({mul},{Num(-constant)})";
        string printed=$"{coefficient}x {(constant>=0?"+":"−")} {Num(Math.Abs(constant))}";expressions[m.Attribute]=expr;
        if(inDiagram)
        {
            s.Measures[k]=m with{DisplayValue=printed};ReplaceImageEqual(s,m.Attribute,expr);Given(s,$"Equal({m.Attribute},{Num(m.Value)})");
            return new(s,"diagram_affine_expression",[Sentence(Description(m.Attribute),Num(m.Value),"cm",phrase)],"Find x.",vars,expressions);
        }
        Given(s,$"Equal({m.Attribute},{expr})");
        return new(s,"prose_affine_expression",[Sentence(Description(m.Attribute),printed,"cm",phrase)],"Find x.",vars,expressions);
    }
    private static bool TryVolume(Scene s,Random rng,int phrase,Dictionary<string,double> vars,Dictionary<string,string> expressions,out TextExample? sample)
    {
        sample=null;
        var options=s.Solids.Where(x=>x.Type is "Cylinder" or "Cone" or "Sphere" or "Cube" or "Cuboid" or "RegularQuadrangularPyramid" or "RightTriangularPrism" or "RightQuadrangularPrism").ToArray();
        if(options.Length==0)return false;var solid=options[rng.Next(options.Length)];string attribute="",rhs="",printed="",desc="";Measure? hidden=null;
        var p=solid.Parameters;string[] a=solid.Names;
        switch(solid.Type)
        {
            case "Cylinder":case "Cone":
                attribute=$"VolumeOf{solid.Type}({string.Join(',',a)})";double coefficient=p[0]*p[0]*p[1]/(solid.Type=="Cone"?3:1);rhs=$"Mul({Num(coefficient)},pi)";printed=Num(coefficient)+"π";
                desc=$"volume of {(solid.Type=="Cone"?"cone":"cylinder")} {string.Concat(a)}";hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"HeightOf{solid.Type}({string.Join(',',a)})");break;
            case "Sphere":
                attribute=$"VolumeOfSphere({a[0]})";double c=4*p[0]*p[0]*p[0]/3;rhs=$"Mul({Num(c)},pi)";printed=Num(c)+"π";desc=$"volume of sphere {a[0]}";
                hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"RadiusOfSphere({a[0]})"||m.Attribute==$"DiameterOfSphere({a[0]})");break;
            case "Cube":case "Cuboid":
                attribute=$"VolumeOf{solid.Type}({a[0]})";rhs=Num(p[0]*p[1]*p[2]);printed=rhs;desc=$"volume of {(solid.Type=="Cube"?"cube":"cuboid")} {a[0]}";
                hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"LengthOfLine({a[0][1]}{a[0][5]})");break;
            case "RegularQuadrangularPyramid":
                attribute=$"VolumeOfQuadrangularPyramid({a[0]},{a[1]})";rhs=Num(p[0]*p[0]*p[1]/3);printed=rhs;desc=$"volume of square pyramid {a[0]}-{a[1]}";
                hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"HeightOfQuadrangularPyramid({a[0]},{a[1]})");break;
            case "RightTriangularPrism":case "RightQuadrangularPrism":
                // Real base coordinates handle trapezoid/kite/equilateral variants.
                string polygon=a[0];V origin=s.P(polygon[0].ToString());V sum=new(0,0,0);
                for(int i=0;i<polygon.Length;i++){var u=s.P(polygon[i].ToString())-origin;var v=s.P(polygon[(i+1)%polygon.Length].ToString())-origin;sum+=new V(u.Y*v.Z-u.Z*v.Y,u.Z*v.X-u.X*v.Z,u.X*v.Y-u.Y*v.X);}
                double area=sum.Norm/2;attribute=$"VolumeOf{(polygon.Length==3?"Triangular":"Quadrangular")}Prism({a[0]},{a[1]})";rhs=Num(area*p[2]);printed=rhs;desc=$"volume of prism {a[0]}-{a[1]}";
                hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"HeightOfTriangularPrism({a[0]},{a[1]})"||m.Attribute==$"LengthOfLine({a[0][0]}{a[1][0]})");break;
        }
        if(hidden is null)return false;
        MakeUnknown(s,hidden,vars);Given(s,$"Equal({attribute},{rhs})");
        sample=new(s,"given_volume",[Sentence(desc,printed,"cm³",phrase)],"Find x.",vars,expressions);return true;
    }
    private static bool TryArea(Scene s,Random rng,int phrase,Dictionary<string,double> vars,Dictionary<string,string> expressions,out TextExample? sample)
    {
        sample=null;var circles=s.Circles.DistinctBy(c=>c.Name).ToArray();
        if(circles.Length>0)
        {
            var circle=circles[rng.Next(circles.Length)];var hidden=s.Measures.FirstOrDefault(m=>m.Attribute==$"RadiusOfCircle({circle.Name})"||m.Attribute==$"DiameterOfCircle({circle.Name})");
            if(hidden is null)return false;MakeUnknown(s,hidden,vars);string c=Num(circle.Radius*circle.Radius);
            Given(s,$"Equal(AreaOfCircle({circle.Name}),Mul({c},pi))");sample=new(s,"given_circle_area",[Sentence($"area of circle {circle.Name}",c+"π","cm²",phrase)],"Find x.",vars,expressions);return true;
        }
        var planes=s.Planes.Where(p=>p.Vertices.Length==4).ToArray();
        if(planes.Length==0)return false;var plane=planes[0];string vtx=plane.Vertices;V origin=s.P(vtx[0].ToString()),sum=new(0,0,0);
        for(int i=0;i<4;i++){var u=s.P(vtx[i].ToString())-origin;var v=s.P(vtx[(i+1)%4].ToString())-origin;sum+=new V(u.Y*v.Z-u.Z*v.Y,u.Z*v.X-u.X*v.Z,u.X*v.Y-u.Y*v.X);}
        var measure=s.Measures.FirstOrDefault(m=>m.Attribute.StartsWith("LengthOfLine")&&Args(m.Attribute)[0].All(c=>vtx.Contains(c)));
        if(measure is null)return false;MakeUnknown(s,measure,vars);string value=Num(sum.Norm/2);Given(s,$"Equal(AreaOfQuadrilateral({vtx}),{value})");
        sample=new(s,"given_base_area",[Sentence($"area of quadrilateral {vtx}",value,"cm²",phrase)],"Find x.",vars,expressions);return true;
    }
    private static bool TryEqualLengths(Scene s,Random rng,int phrase,Dictionary<string,double> vars,Dictionary<string,string> expressions,out TextExample? sample)
    {
        sample=null;var lengths=s.Measures.Where(m=>m.Attribute.StartsWith("LengthOfLine")).ToArray();
        var pairs=(from first in lengths from second in lengths where string.CompareOrdinal(first.Attribute,second.Attribute)<0&&Math.Abs(first.Value-second.Value)<.00001 select(first,second)).ToArray();
        if(pairs.Length==0)return false;var (left,right)=pairs[rng.Next(pairs.Length)];MakeUnknown(s,left,vars);
        Given(s,$"Equal({left.Attribute},{right.Attribute})");string a=Args(left.Attribute)[0],b=Args(right.Attribute)[0];
        sample=new(s,"given_equal_lengths",[$"Segments {a} and {b} have equal lengths."],"Find x.",vars,expressions);return true;
    }
    private static void MakeUnknown(Scene s,Measure m,Dictionary<string,double> vars)
    {
        int i=s.Measures.IndexOf(m);s.Measures[i]=m with{DisplayValue="x"};ReplaceImageEqual(s,m.Attribute,"x");vars["x"]=m.Value;
    }
    public static string Description(string attr)
    {
        string[] a=Args(attr);
        return Name(attr) switch{
            "LengthOfLine"=>$"length of segment {a[0]}","RadiusOfCircle"=>$"radius of circle {a[0]}","DiameterOfCircle"=>$"diameter of circle {a[0]}",
            "RadiusOfSphere"=>$"radius of sphere {a[0]}","DiameterOfSphere"=>$"diameter of sphere {a[0]}",
            "HeightOfCylinder"=>$"height of cylinder {string.Concat(a)}","HeightOfCone"=>$"perpendicular height of cone {string.Concat(a)}","BusbarOfCone"=>$"slant height of cone {string.Concat(a)}",
            "SideLengthOfCube"=>$"side length of cube {a[0]}","HeightOfQuadrangularPyramid"=>$"perpendicular height of square pyramid {a[0]}-{a[1]}",
            "HeightOfTriangularPrism"=>$"height of prism {a[0]}-{a[1]}","HeightOfTriangle"=>$"altitude from {a[0][0]} to {a[0][1..]} in triangle {a[0]}",
            "HeightOfQuadrilateral"=>$"distance between the parallel sides of quadrilateral {a[0]}",_=>throw new InvalidDataException("Unsupported prose quantity "+attr)};
    }
    private static string Sentence(string desc,string value,string unit,int phrase)=>phrase switch{
        0=>$"The {desc} is {value} {unit}.",1=>$"The {desc} measures {value} {unit}.",2=>$"The given {desc} is {value} {unit}.",
        3=>$"The value given for the {desc} is {value} {unit}.",4=>$"For the figure shown, the {desc} is {value} {unit}.",_=>$"In this figure, the {desc} measures {value} {unit}."};
    private static string Question(Scene s)
    {
        if(s.Solids.Count>0)
        {
            var solid=s.Solids[0];string label=string.Join('-',solid.Names);
            return solid.Type switch{
                "Cone"=>$"Find the diameter of base circle {solid.Names[0]}.","Sphere"=>$"Find the surface area of sphere {label}.",
                "Cylinder"=>$"Find the volume of cylinder {string.Concat(solid.Names)}.","Cube"=>$"Find the surface area of cube {label}.",
                "Cuboid"=>$"Find the volume of cuboid {label}.",_=>"Find the volume of the solid shown."};
        }
        return "Describe the geometric configuration shown.";
    }
    public static string Glyph(string clause)
    {
        var a=Args(clause);return a[0]+(clause.StartsWith("Parallel")?" ∥ ":" ⊥ ")+a[1];
    }
    public static void RebindEvidence(Scene s)
    {
        for(int i=0;i<s.Clauses.Count;i++)
        {
            var c=s.Clauses[i];
            if(c.Section=="image_cdl"&&c.Evidence=="visible_dimension")
            {
                string attr=Left(c.Text);int k=s.Measures.FindIndex(m=>m.Attribute==attr);if(k<0)throw new InvalidDataException("No matching dimension");s.Clauses[i]=c with{DrawIds=[$"dim:{k}"]};
            }
            if(c.Section=="image_cdl"&&c.Evidence=="visible_relation_symbol")
            {
                int k=s.Texts.FindIndex(t=>t.Kind=="relation_symbol"&&t.Text==Glyph(c.Text));if(k<0)throw new InvalidDataException("No matching relation mark");s.Clauses[i]=c with{DrawIds=[$"text:{k}"]};
            }
        }
    }
}
