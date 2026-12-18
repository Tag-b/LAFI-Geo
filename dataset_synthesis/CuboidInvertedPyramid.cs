using System.Drawing;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public const string CuboidInvertedPyramidFamily="cuboid_inverted_rectangular_pyramid";

    // The cuboid is a reference frame, not material to add to the enclosed
    // pyramid. The apex is on the bottom face; its position is not a given.
    static void CuboidInvertedPyramid(B b,int k,Random rng,bool language)
    {
        if(k is <0 or >3)throw new ArgumentOutOfRangeException(nameof(k));
        double width=rng.Next(24,41)/2.0,depth=rng.Next(10,21)/2.0,height=rng.Next(12,23)/2.0;
        double px=width*(k==0?.5:k==1?.38:k==2?.62:rng.Next(23,41)/100.0);
        double py=depth*(k==0?.5:k==1?.4:k==2?.65:rng.Next(57,78)/100.0);
        float scale=(float)Math.Min(475/(width+.65*depth),365/(height+.38*depth));
        const float left=210,bottom=565;
        PointF Q(R.V p)=>new(left+(float)(p.X+.65*p.Y)*scale,bottom-(float)(p.Z+.38*p.Y)*scale);
        b.Box("ABCDEFGH",0,0,0,width,depth,height,left,bottom,scale,"reference frame enclosing one pyramid",false);
        foreach(var item in b.Points)b.Screen[item.Key]=Q(item.Value);
        b.P("P",new(px,py,0),Q(new(px,py,0)));
        b.P("M",new(width,py,0),Q(new(width,py,0)));

        foreach(string face in new[]{"EFP","FGP","GHP","HEP"})b.Face(face);
        b.C("Coplanar(U,ABCDP)");b.C("Coplanar(V,EFGH)");
        b.C("Collinear(BMC)");b.Face("PM");
        b.Fact("Rectangle(EFGH)");b.Fact("PerpendicularBetweenLine(PM,BC)");
        b.S.Geometry.Add(new("GeneralPyramid",["EFGH","P"],[width,depth,height],
            "EFGHP".ToDictionary(c=>c.ToString(),c=>b.Points[c.ToString()])));
        b.Roles.Add(new{base_vertices="EFGH",apex="P",role="one inverted rectangular-base pyramid inside the reference cuboid; shared top base, apex on bottom plane; no additive-volume or subtraction assertion"});

        var d=b.S.D;
        // A wire frame keeps the four internal dashed edges visible. Some
        // variants omit the three hidden frame edges as textbook diagrams do.
        string[] hidden=["AD","DC","DH"];
        if(k%2==1)foreach(string edge in hidden)d.Line(b.Screen[edge[..1]],b.Screen[edge[1..]],true);
        foreach(string edge in new[]{"AB","BC","CG","GF","FE","EA","EH","HG","BF"})
            d.Line(b.Screen[edge[..1]],b.Screen[edge[1..]]);
        foreach(char n in "EFGH")d.Line(b.Screen[n.ToString()],b.Screen["P"],true);
        d.Line(b.Screen["P"],b.Screen["M"],true);
        d.Right(b.Screen["M"],b.Screen["P"],b.Screen["C"]);
        d.Ellipse(b.Screen["P"].X,b.Screen["P"].Y,2.5f,2.5f,fill:Color.Black);

        void Ticks(string edge,int count){
            var a=b.Screen[edge[..1]];var z=b.Screen[edge[1..]];
            float dx=z.X-a.X,dy=z.Y-a.Y,len=MathF.Sqrt(dx*dx+dy*dy);
            for(int i=0;i<count;i++){
                float shift=(i-(count-1)/2f)*6;
                var m=new PointF((a.X+z.X)/2+dx/len*shift,(a.Y+z.Y)/2+dy/len*shift);
                d.Line(Add(m,-dy/len*6,dx/len*6),Add(m,dy/len*6,-dx/len*6));
            }
        }
        foreach(string edge in new[]{"EF","GH"})Ticks(edge,1);
        foreach(string edge in new[]{"EH","FG"})Ticks(edge,2);
        // These opposite-edge equalities are already implied by Cuboid. The
        // single and double groups do not equate adjacent top edges.

        void Dimension(string edge,double value,PointF offset,PointF labelOffset,string role,bool prose=false,string? symbol=null){
            string attribute=$"LengthOfLine({edge})";
            var a=b.Points[edge[..1]];var z=b.Points[edge[1..]];
            var da=Add(Q(a),offset.X,offset.Y);var dz=Add(Q(z),offset.X,offset.Y);
            var label=Add(new((da.X+dz.X)/2,(da.Y+dz.Y)/2),labelOffset.X,labelOffset.Y);
            if(!prose){d.Line(Q(a),da);d.Line(Q(z),dz);d.SpanArrow(da,dz);}
            b.Promote=prose;
            if(symbol is null)b.NumericUnit(attribute,value,"cm",role,label);
            else b.SymbolUnit(attribute,symbol,value,"cm",role,label);
            b.Span(attribute,a,z,new((a.X+z.X)/2,(a.Y+z.Y)/2,(a.Z+z.Z)/2),0,"edge_length",value);
            b.RelationEvidence.Add(new{kind="cuboid_pyramid_dimension",attribute,world_from=a,world_to=z,
                screen_from=Q(a),screen_to=Q(z),dimension_from=da,dimension_to=dz,label_at=label,
                value,source=prose?"prose":"diagram",symbol});
        }
        Dimension("AB",width,new(0,56),new(0,26),"front bottom edge length",language);
        Dimension("BC",depth,new(36,38),new(32,27),"bottom depth");
        Dimension("CG",height,new(70,0),new(49,0),"vertical frame height",symbol:k==2?"h":null);
        if(k==1){
            // Place names after all dimension lines. Keep each name closest
            // to its actual vertex and never paint a white box over a line.
            using var font=new Font("Times New Roman",23,FontStyle.Italic,GraphicsUnit.Pixel);
            using var graphics=Graphics.FromImage(d.Bitmap);
            foreach(var (n,dx,dy) in new[]{("A",-22f,20f),("B",-22f,23f),("C",20f,-25f),("D",-25f,-18f),
                ("E",-24f,0f),("F",-20f,-26f),("G",22f,-28f),("H",-18f,-22f),("P",-28f,-2f),("M",12f,20f)}){
                var anchor=b.Screen[n];var size=graphics.MeasureString(n,font,int.MaxValue,StringFormat.GenericTypographic);
                var candidates=new[]{new PointF(dx,dy)}.Concat(from radius in new[]{28f,36f,44f}
                    from angle in Enumerable.Range(0,24)
                    let t=angle*Math.PI/12
                    orderby Math.Pow(radius*Math.Cos(t)-dx,2)+Math.Pow(radius*Math.Sin(t)-dy,2)
                    select new PointF(radius*(float)Math.Cos(t),radius*(float)Math.Sin(t)));
                bool placed=false;
                foreach(var offset in candidates){
                    var at=Add(anchor,offset.X,offset.Y);
                    double distance=offset.X*offset.X+offset.Y*offset.Y;
                    if(b.Screen.Any(p=>p.Key!=n&&Math.Pow(at.X-p.Value.X,2)+Math.Pow(at.Y-p.Value.Y,2)<distance+25))continue;
                    var box=new RectangleF(at.X-size.Width/2-2,at.Y-size.Height/2-1,size.Width+8,size.Height+4);
                    if(box.Left<8||box.Top<8||box.Right>952||box.Bottom>712||
                        d.Labels.Any(l=>box.IntersectsWith(new RectangleF(l.X-2,l.Y-2,l.Width+4,l.Height+4))))continue;
                    bool clear=true;var pixels=Rectangle.Ceiling(box);
                    for(int y=pixels.Top;y<pixels.Bottom&&clear;y++)for(int x=pixels.Left;x<pixels.Right;x++){
                        var color=d.Bitmap.GetPixel(x,y);
                        if(color.R<160&&color.G<160&&color.B<160){clear=false;break;}
                    }
                    if(!clear)continue;
                    b.VisibleName(n,offset.X,offset.Y);placed=true;break;
                }
                if(!placed)throw new InvalidDataException("No clear vertex-name position: "+n);
            }
        }
        b.RelationEvidence.Add(new{kind="cuboid_inverted_rectangular_pyramid",variant=k,
            cuboid="ABCDEFGH",pyramid_base="EFGH",apex="P",apex_world=b.Points["P"],
            shared_face="EFGH",side_faces=new[]{"EFP","FGP","GHP","HEP"},
            bottom_plane="ABCDP",foot="M",foot_on="BC",right_angle_lines=new[]{"PM","BC"},
            tick_groups=new[]{new[]{"EF","GH"},new[]{"EH","FG"}},hidden_frame_edges=k%2==1?hidden:[],
            projection=new{left,bottom,scale,depth_x=.65,depth_y=.38},
            apex_position_given=false,midpoint_asserted=false,independent_new_synthetic_geometry=true});
    }
}
