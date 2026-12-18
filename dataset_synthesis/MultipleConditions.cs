using HilbertAligned;

namespace HilbertText;

public record AdditionalGiven(string Clause,string Origin,string DiagramPolicy);

public static class MultipleConditions
{
    public static int Maximum(string family)=>family switch{
        "sphere" or "parallel_lines" or "perpendicular_lines" or "parallel_planes" or "perpendicular_planes" or "line_parallel_plane" or "line_perpendicular_plane"=>3,
        "cube" or "cuboid" or "circle_diameter" or "three_view_cone" or "three_view_cuboid"=>4,_=>5};

    public static TextExample Expand(TextExample sample,int wanted,Random rng,bool visual)
    {
        if(wanted==0||wanted==1)return sample;
        var s=sample.Scene;var pairs=s.Clauses.Where(c=>c.Section=="text_cdl").Select((c,i)=>(Clause:c.Text,Prose:sample.GivenProse[i])).ToList();
        var used=pairs.Select(p=>p.Clause).ToHashSet();
        var usedAttributes=pairs.Where(p=>p.Clause.StartsWith("Equal(")).Select(p=>TextConditions.Left(p.Clause)).ToHashSet();
        var candidates=s.Clauses.Where(c=>c.Section=="image_cdl").DistinctBy(c=>c.Text).OrderBy(_=>rng.Next()).OrderBy(Rank).ToArray();
        var ledger=new List<AdditionalGiven>();
        foreach(var clause in candidates)
        {
            if(pairs.Count==wanted)break;
            if(used.Contains(clause.Text))continue;
            if(clause.Text.StartsWith("Equal(")&&usedAttributes.Contains(TextConditions.Left(clause.Text)))continue;
            string? prose=Prose(clause.Text,rng.Next(3)+(visual?3:0));if(prose is null)continue;
            string policy="retained_in_image";
            if(clause.Evidence=="visible_dimension")
            {
                string attr=TextConditions.Left(clause.Text);var m=s.Measures.FirstOrDefault(m=>m.Attribute==attr);
                if(m is null||m.DisplayValue is not null||clause.Text!=$"Equal({attr},{TextConditions.Num(m.Value)})")continue;
                if(rng.Next(2)==0)
                {
                    s.Measures.Remove(m);s.Clauses.Remove(clause);policy="removed_numeric_annotation";
                    string hint=attr.StartsWith("Radius")?"r":attr.StartsWith("Diameter")?"d":attr.StartsWith("Height")?"h":attr.StartsWith("Busbar")?"l":"";
                    if(hint.Length>0&&!s.Parameters.ContainsKey("three_view"))s.Texts.Add(new(hint,(m.From+m.To)*.5,"math_label"));
                }
            }
            else if(clause.Evidence=="visible_relation_symbol"&&rng.Next(2)==0)
            {
                string glyph=TextConditions.Glyph(clause.Text);int k=s.Texts.FindIndex(t=>t.Kind=="relation_symbol"&&t.Text==glyph);
                if(k<0)throw new InvalidDataException("Relation mark missing during expansion");
                s.Texts.RemoveAt(k);s.Clauses.Remove(clause);policy="removed_relation_symbol";
            }
            pairs.Add((clause.Text,prose));used.Add(clause.Text);
            if(clause.Text.StartsWith("Equal("))usedAttributes.Add(TextConditions.Left(clause.Text));
            ledger.Add(new(clause.Text,"existing_image_fact",policy));
        }
        if(pairs.Count!=wanted)throw new InvalidDataException($"Insufficient explicit conditions: {pairs.Count}/{wanted}");
        pairs=pairs.OrderBy(_=>rng.Next()).ToList();s.Clauses.RemoveAll(c=>c.Section=="text_cdl");
        for(int i=0;i<pairs.Count;i++)s.Clauses.Add(new("text_cdl",pairs[i].Clause,"visible_embedded_prose",[$"prose:{i}"]));
        return sample with{Mode="multi_"+sample.Mode,GivenProse=pairs.Select(p=>p.Prose).ToArray(),BaseMode=sample.Mode,AdditionalGivens=ledger};
    }

    private static int Rank(Clause c)
    {
        if(c.Evidence=="visible_dimension")return 0;
        if(c.Text.StartsWith("Equal(")||c.Text.StartsWith("Parallel")||c.Text.StartsWith("Perpendicular"))return 1;
        string n=TextConditions.Name(c.Text);
        return n is "Point" or "Plane" or "IsCentreOfCircle" or "IsCentreOfSphere"?3:2;
    }

    private static string Sentence(string desc,string value,string unit,int phrase)=>phrase switch{
        0=>$"The {desc} is {value} {unit}.",1=>$"The {desc} measures {value} {unit}.",2=>$"The given {desc} is {value} {unit}.",
        3=>$"The value given for the {desc} is {value} {unit}.",4=>$"For the figure shown, the {desc} is {value} {unit}.",_=>$"In this figure, the {desc} measures {value} {unit}."};

    public static string? Prose(string clause,int phrase)
    {
        string n=TextConditions.Name(clause);string[] a=TextConditions.Args(clause);
        if(n=="Equal")
        {
            string lhs=TextConditions.Left(clause),rhs=clause[(7+lhs.Length)..^1];
            string kind=TextConditions.Name(lhs);string[] ids=TextConditions.Args(lhs);
            if(kind=="MeasureOfAngle"&&rhs=="90")return $"Angle {ids[0]} measures 90 degrees.";
            if(kind=="DiameterOfCircle"&&rhs.StartsWith("DiameterOfCircle("))return $"Circles {ids[0]} and {TextConditions.Args(rhs)[0]} have equal diameters.";
            if(!double.TryParse(rhs,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _))return null;
            try{return Sentence(TextConditions.Description(lhs),rhs,"cm",phrase);}catch(InvalidDataException){return null;}
        }
        if(n.StartsWith("Parallel")||n.StartsWith("Perpendicular"))
        {
            string relation=n.StartsWith("Parallel")?"parallel":"perpendicular";
            if(phrase<3)return n.EndsWith("LineAndPlane")?$"Line {a[0]} is {relation} to plane {a[1]}.":n.EndsWith("Plane")?$"Plane {a[0]} is {relation} to plane {a[1]}.":$"Line {a[0]} is {relation} to line {a[1]}.";
            return n.EndsWith("LineAndPlane")?$"The line {a[0]} and plane {a[1]} are {relation}.":n.EndsWith("Plane")?$"The planes {a[0]} and {a[1]} are {relation}.":$"The lines {a[0]} and {a[1]} are {relation}.";
        }
        return n switch{
            "Cylinder"=>$"The solid {string.Concat(a)} is a right circular cylinder.",
            "Cone"=>$"The solid {string.Concat(a)} is a right circular cone.",
            "Sphere"=>$"The surface {a[0]} belongs to a sphere.",
            "Cube"=>$"The solid {a[0]} is a cube.","Cuboid"=>$"The solid {a[0]} is a cuboid.",
            "RegularQuadrangularPyramid"=>$"The base {a[0]} and apex {a[1]} form a regular square pyramid.",
            "RightTriangularPrism"=>$"The prism with bases {a[0]} and {a[1]} is a right triangular prism.",
            "RightQuadrangularPrism"=>$"The prism with bases {a[0]} and {a[1]} is a right quadrangular prism.",
            "Prism"=>$"Planes {a[0]} and {a[1]} are the bases of a prism.",
            "Circle"=>$"The curve {a[0]} is a circle.","Plane"=>$"The region {a[0]} lies in a plane.","Point"=>$"The label {a[0]} denotes a point.",
            "IsCentreOfCircle"=>$"Point {a[0]} is the centre of circle {a[1]}.","IsCentreOfSphere"=>$"Point {a[0]} is the centre of sphere {a[1]}.",
            "IsMidpointOfLine"=>$"Point {a[0]} is the midpoint of segment {a[1]}.",
            "IsDiameterOfCircle"=>$"Segment {a[0]} is a diameter of circle {a[1]}.",
            "Square"=>$"Quadrilateral {a[0]} is a square.","Trapezoid"=>$"Quadrilateral {a[0]} is a trapezoid.",
            "RightTrapezoid"=>$"Quadrilateral {a[0]} is a right trapezoid.","Kite"=>$"Quadrilateral {a[0]} is a kite.",
            "EquilateralTriangle"=>$"Triangle {a[0]} is equilateral.",
            "RightTriangle"=>$"Triangle {a[0]} has a right angle at {a[0][1]}.",
            "IsoscelesTriangle"=>$"Triangle {a[0]} is isosceles with vertex {a[0][0]}.",
            "IsoscelesRightTriangle"=>$"Triangle {a[0]} is right-angled and isosceles at {a[0][0]}.",
            "IsAltitudeOfQuadrilateral"=>$"Segment {a[0]} is an altitude between sides {a[1][0]}{a[1][3]} and {a[1][1]}{a[1][2]} of quadrilateral {a[1]}.",
            _=>null};
    }
}
