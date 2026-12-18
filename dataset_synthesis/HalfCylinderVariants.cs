using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public const int HalfCylinderVariantCount=8;
    public static bool IsHalfCylinderFamily(string family)=>family is "half_cylinder_radius" or "half_cylinder_diameter";
    public static string HalfCylinderVariantName(int variant)=>new[]{
        "arch_arrow_symbol","arch_arrow_numeric","arch_bracket_symbol","arch_bracket_numeric_mirrored",
        "trough_arrow_symbol","trough_arrow_numeric","trough_bracket_symbol_mirrored","trough_bracket_numeric"}[variant];

    static void HalfCylinderVariant(B b,string family,int variant,Random rng,bool language)
    {
        if(variant<0||variant>=HalfCylinderVariantCount)throw new ArgumentOutOfRangeException(nameof(variant));
        bool trough=(variant&4)!=0,plain=(variant&2)!=0,numeric=(variant&1)!=0,mirrored=variant is 3 or 6;
        bool centreDots=variant is not (1 or 4),diameter=family=="half_cylinder_diameter";
        double r=rng.Next(20,61)/10.0,h=Math.Round(r*rng.Next(26,51)/10.0,2),alpha=.72,beta=.28;
        float sc=rng.Next(76,111)/(float)r,mirror=mirrored?-1:1,sectionSign=trough?-1:1;
        float cx=mirrored?700:260,cy=trough?405:555;var d=b.S.D;
        PointF Q(R.V p)=>new(cx+mirror*(float)(p.X+alpha*p.Y)*sc,cy-(float)(p.Z+beta*p.Y)*sc);
        R.V CurveWorld(double t,double y)=>new(r*Math.Cos(t),y,sectionSign*r*Math.Sin(t));
        PointF Curve(double t,double y)=>Q(CurveWorld(t,y));
        double tangent=trough?Math.Atan2(alpha,beta):Math.PI-Math.Atan2(alpha,beta);
        var section=Enumerable.Range(0,181).Select(i=>CurveWorld(i*Math.PI/180,0)).ToArray();
        var skinFront=Enumerable.Range(0,91).Select(i=>Curve(tangent*i/90,0));
        var skinBack=Enumerable.Range(0,91).Select(i=>Curve(tangent*(1-i/90.0),h));
        d.Polygon(skinFront.Concat(skinBack).ToArray(),Color.FromArgb(238,244,248));
        R.V[] cut=[new(-r,0,0),new(r,0,0),new(r,h,0),new(-r,h,0)];
        if(trough)d.Polygon(cut.Select(Q).ToArray(),Color.FromArgb(250,251,252));
        d.Polygon(section.Select(Q).ToArray(),Color.White);
        d.Line(Curve(tangent,0),Curve(tangent,h));d.Line(Curve(0,0),Curve(0,h));
        var extrusion=new PointF(mirror*(float)(alpha*h)*sc,(float)(-beta*h)*sc);
        b.RelationEvidence.Add(new{kind="half_cylinder_surface",tangent_parameter=tangent,section_sign=sectionSign,mirror_x=mirror,
            front=Curve(tangent,0),back=Curve(tangent,h),extrusion,visible_back_arc_degrees=tangent*180/Math.PI});
        b.Cylinder("O","P",r,h,"half-cylinder supporting parent");b.Points["P"]=new(0,h,0);b.Fact("HalfCylinder(O,P)");
        if(centreDots)foreach(double y in new[]{0.0,h}){var c=Q(new(0,y,0));d.Ellipse(c.X,c.Y,2.6f,2.6f,fill:Color.Black);}

        string attr=$"{(diameter?"Diameter":"Radius")}OfCircle(O)";double value=(diameter?2:1)*r;
        R.V from=new(diameter?-r:0,0,0),to=new(r,0,0);var front=Q(from);var end=Q(to);
        PointF da,db,label;
        // Both styles expose the selected endpoints. A number next to the
        // physical cut edge alone is not sufficient radius/diameter evidence.
        float dimensionY=cy+(trough?(float)(r*sc):0)+35;
        da=new(front.X,dimensionY);db=new(end.X,dimensionY);
        if(plain){d.Line(da,db);foreach(var q in new[]{da,db})d.Line(Add(q,0,-6),Add(q,0,6));}
        else d.SpanArrow(da,db);
        d.Line(front,Add(da,0,7));d.Line(end,Add(db,0,7));label=new((da.X+db.X)/2,dimensionY+32);
        b.NumericUnit(attr,value,"cm",diameter?"cut-face diameter":"cut-face radius",label);
        b.Span(attr,from,to,new(0,0,0),r,diameter?"diameter":"radius",value);
        b.RelationEvidence.Add(new{kind="half_cylinder_radial_label",attribute=attr,style=plain?"bracket":"arrows",
            world_from=from,world_to=to,screen_from=front,screen_to=end,dimension_from=da,dimension_to=db,label_at=label,
            value,label_text=F(value)+" cm",endpoint_ticks=plain});

        // Choose a real silhouette generator for the external axial dimension,
        // so its witness line cannot cut through the inverted curved surface.
        float len=MathF.Sqrt(extrusion.X*extrusion.X+extrusion.Y*extrusion.Y);
        var normal=new PointF(-extrusion.Y/len,extrusion.X/len);
        double support=new[]{0.0,tangent,Math.PI}.MaxBy(t=>{
            var q=Curve(t,0);return(q.X-cx)*normal.X+(q.Y-cy)*normal.Y;});
        R.V heightFrom=CurveWorld(support,0),heightTo=CurveWorld(support,h);PointF heightLabel;
        string heightText=numeric?F(h)+" cm":"h cm";
        if(plain){
            var a=Q(heightFrom);var z=Q(heightTo);
            PointF Shift(PointF p,float offset)=>new(p.X+normal.X*offset,p.Y+normal.Y*offset);
            var start=Shift(a,38);var finish=Shift(z,38);d.Line(start,finish);
            foreach(var q in new[]{start,finish})d.Line(Shift(q,-6),Shift(q,6));
            d.Line(Shift(a,5),Shift(a,46));d.Line(Shift(z,5),Shift(z,46));
            heightLabel=Shift(new((start.X+finish.X)/2,(start.Y+finish.Y)/2),32);
            b.RelationEvidence.Add(new{kind="axial_height_dimension",style="bracket",attribute="HeightOfCylinder(O,P)",world_from=heightFrom,world_to=heightTo,
                screen_from=a,screen_to=z,dimension_from=start,dimension_to=finish,normal,offset=38,value=h,label_text=heightText,label_at=heightLabel});
        }else heightLabel=b.AxialDimension("HeightOfCylinder(O,P)",heightFrom,heightTo,Q(heightFrom),Q(heightTo),h,heightText);
        if(numeric)b.NumericUnit("HeightOfCylinder(O,P)",h,"cm","axial height",heightLabel);
        else b.SymbolUnit("HeightOfCylinder(O,P)","h",h,"cm","axial height",heightLabel);
        b.RelationEvidence.Add(new{kind="half_cylinder_variant",variant,layout=HalfCylinderVariantName(variant),trough,bracket=plain,numeric_height=numeric,
            centre_dots=centreDots,section_sign=sectionSign,mirror_x=mirror,retained_angle_degrees=180,radius=r,height=h,
            section,visible_flat_cut_face=trough?cut:Array.Empty<R.V>(),projection=new{cx,cy,scale=sc,depth_x=alpha,depth_y=beta},
            world_axis_from=new R.V(0,0,0),world_axis_to=new R.V(0,h,0)});
        if(language)b.Prose.Add("The solid is half of a right circular cylinder cut through its axis.");
    }
}
