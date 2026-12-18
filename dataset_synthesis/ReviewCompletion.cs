using System.Drawing;
using System.Text;
using System.Text.Json;
using HilbertText;
using R=HilbertReviewedV11;

namespace HilbertFull;

public static partial class FocusedV13
{
    public static readonly string[] CompletionFamilies=["frustum_outline","frustum_dimensions","half_cylinder_radius","half_cylinder_diameter","sphere_measure_pair","symbol_height_cylinder","named_box_diagonal","triangular_prism_altitude","coplanar_segments","cylinders_before_after","hourglass_prism","sparse_cylinder_in_sphere",CuboidInvertedPyramidFamily];
    sealed partial class B
    {
        public readonly List<object> Spans=[];
        public readonly List<object> RelationEvidence=[];
        public readonly Dictionary<string,string> VisibleNames=[];
        public void Span(string attr,R.V from,R.V to,R.V centre,double radius,string kind,double value,string unit="cm")
            =>Spans.Add(new{attribute=attr,from,to,centre,radius,kind,value,unit});
        public void VisibleName(string name,float dx=0,float dy=-22){Name(name,dx,dy);VisibleNames[name]=name;}
        public PointF AxialDimension(string attribute,R.V from,R.V to,PointF front,PointF back,double value,string labelText)
        {
            float dx=back.X-front.X,dy=back.Y-front.Y,len=MathF.Sqrt(dx*dx+dy*dy);
            if(len<30)throw new InvalidDataException("Axial dimension too short");
            var normal=new PointF(-dy/len,dx/len);const float offset=38;
            PointF Shift(PointF p,float distance)=>new(p.X+normal.X*distance,p.Y+normal.Y*distance);
            var a=Shift(front,offset);var z=Shift(back,offset);
            S.D.SpanArrow(a,z);
            S.D.Line(Shift(front,5),Shift(front,offset+8));S.D.Line(Shift(back,5),Shift(back,offset+8));
            var labelAt=Shift(new((a.X+z.X)/2,(a.Y+z.Y)/2),32);
            RelationEvidence.Add(new{kind="axial_height_dimension",attribute,world_from=from,world_to=to,screen_from=front,screen_to=back,dimension_from=a,dimension_to=z,normal,offset,value,label_text=labelText,label_at=labelAt});
            return labelAt;
        }
    }
    static B MakeCompletion(string family,int k,int seed,bool language)
    {
        var rng=new Random(seed);double u=rng.Next(70,701)/100.0;
        var b=new B(false);var d=b.S.D;
        switch(family){
        case CuboidInvertedPyramidFamily:CuboidInvertedPyramid(b,k,rng,language);break;
        case SparseSphereCylinderFamily:SparseCylinderInSphere(b,k,rng,language);break;
        case "hourglass_prism":HourglassPrism(b,k,rng,language);break;
        case "frustum_outline":case "frustum_dimensions":
        {
            double big=5*u,small=(k%3+1)*u,h=(8+k%3)*u;bool inverted=k%2==1;
            float large=rng.Next(130,186),topR=(float)(large*small/big),lo=rng.Next(210,261),hi=rng.Next(550,601),largeY=inverted?lo:hi,smallY=inverted?hi:lo;
            d.Line(new(480-large,largeY),new(480-topR,smallY));d.Line(new(480+large,largeY),new(480+topR,smallY));
            if(inverted){d.Arc(480,smallY,topR,topR*.24f,0,180);d.Arc(480,smallY,topR,topR*.24f,180,180,true);d.Ellipse(480,largeY,large,large*.24f);}
            else{d.Arc(480,largeY,large,large*.24f,0,180);d.Arc(480,largeY,large,large*.24f,180,180,true);d.Ellipse(480,smallY,topR,topR*.24f);}
            b.C("Cocircular(O)");b.C("Cocircular(P)");b.Face("OP");b.Fact("ConicalFrustum(O,P)");
            b.Points["O"]=new(0,0,0);b.Points["P"]=new(0,0,h);b.S.Geometry.Add(new("Frustum",["O","P"],[big,small,h]));
            b.Roles.Add(new{entity="ConicalFrustum(O,P)",role="one retained frustum; O is larger base"});
            if(family=="frustum_dimensions"){
                d.Line(new(480-large,largeY),new(480,largeY));d.Line(new(480-topR,smallY),new(480,smallY));
                d.Ellipse(480,largeY,2.5f,2.5f,fill:Color.Black);d.Ellipse(480,smallY,2.5f,2.5f,fill:Color.Black);
                b.NumericUnit("RadiusOfCircle(O)",big,"cm","larger base radius",new(400,largeY-70));
                b.NumericUnit("RadiusOfCircle(P)",small,"cm","smaller base radius",new(445,smallY-60));
                d.Line(new(735,lo),new(735,hi));d.Line(new(725,lo),new(745,lo));d.Line(new(725,hi),new(745,hi));
                b.SymbolUnit("HeightOfFrustum(O,P)","h",h,"cm","perpendicular frustum height",new(795,410));
                b.Span("RadiusOfCircle(O)",new(-big,0,0),new(0,0,0),new(0,0,0),big,"radius",big);
                b.Span("RadiusOfCircle(P)",new(-small,0,h),new(0,0,h),new(0,0,h),small,"radius",small);
            }
            if(language)b.Prose.Add("The solid is a right circular conical frustum.");break;
        }
        case "half_cylinder_radius":case "half_cylinder_diameter":
            HalfCylinderVariant(b,family,k,rng,language);break;
        case "sphere_measure_pair":
        {
            double[] radii=[(2+k%2)*u,(5+k%3)*u];float[] centres=[250,690],sizes=[82,145];
            for(int i=0;i<2;i++){
                string id=i==0?"A":"B";float cx=centres[i],cy=425,size=sizes[i];double r=radii[i];
                d.Ellipse(cx,cy,size,size);d.Ellipse(cx,cy,size*(k%2==0?1:.23f),size*(k%2==0?.24f:1));
                d.Text(id,new(cx,cy-size-30),"name");b.VisibleNames[id]=id;b.Sphere(id,r,new(i*20*u,0,0),i==0?"left sphere":"right sphere");
                double angle=(k%2==0?-.45:-Math.PI/2),factor=k==1||k==2&&i==1?-1:0;bool diameter=factor<0;
                PointF Rim(double f)=>new(cx+(float)(size*f*Math.Cos(angle)),cy+(float)(size*f*Math.Sin(angle)));
                d.Line(Rim(factor),Rim(1));if(k%3!=2)d.Ellipse(cx,cy,2.3f,2.3f,fill:Color.Black);
                string attr=$"{(diameter?"Diameter":"Radius")}OfSphere({id})";double value=(diameter?2:1)*r;
                b.NumericUnit(attr,value,"cm",id+" sphere "+(diameter?"diameter":"radius"),new(cx,cy+size+42));
                R.V c=new(i*20*u,0,0);b.Span(attr,new(c.X+factor*r*Math.Cos(angle),c.Y, factor*r*Math.Sin(angle)),new(c.X+r*Math.Cos(angle),c.Y,r*Math.Sin(angle)),c,r,diameter?"diameter":"radius",value);
            }
            if(language){b.Prose.Add("The two spheres are similar.");b.Fact("SimilarBetweenSphere(A,B)","text_cdl");}break;
        }
        case "symbol_height_cylinder":
        {
            double r=(3+k)*u,h=(8+k)*u;Cyl(d,430,220,140,345);b.Cylinder("O","P",r,h,"single closed cylinder");
            d.Line(new(290,220),new(430,220));d.Ellipse(430,220,2.5f,2.5f,fill:Color.Black);
            string unit=k%2==0?"mm":"cm";b.NumericUnit("RadiusOfCircle(P)",r,unit,"top base radius",new(360,180));
            d.Line(new(680,220),new(680,565));foreach(float y in new[]{220f,565f})d.Line(new(667,y),new(693,y));
            b.SymbolUnit("HeightOfCylinder(O,P)",k%3==0?"h":k%3==1?"x":"c",h,unit,"cylinder height",new(750,395));
            b.Span("RadiusOfCircle(P)",new(-r,0,h),new(0,0,h),new(0,0,h),r,"radius",r,unit);
            if(language)b.Prose.Add("The cylinder is closed at both circular ends.");break;
        }
        case "named_box_diagonal":
        {
            string names=NamedBoxVertices(k);bool cube=k>=4;
            double a=(5+k)*u,dep=cube?a:(3+k%2)*u,h=cube?a:(4+k%3)*u;
            float scale=(float)Math.Min(450/(a+.5*dep),360/(h+.28*dep));
            b.Box(names,0,0,0,a,dep,h,245,590,scale,"named "+(cube?"cube":"cuboid"),cube:cube);
            if(cube){
                foreach(var (i,j) in new[]{(0,1),(1,2),(0,4)})Tick(d,b.Screen[names[i].ToString()],b.Screen[names[j].ToString()]);
                b.RelationEvidence.Add(new{kind="cube_equal_axis_ticks",edges=new[]{$"{names[0]}{names[1]}",$"{names[1]}{names[2]}",$"{names[0]}{names[4]}"},evidence="matching ticks on the three edge directions; captured by Cube without redundant equalities"});
            }
            for(int i=0;i<8;i++)b.VisibleName(names[i].ToString(),i==3?0:i%4==1||i%4==2?17:-17,i==3?-30:i==5?20:i>=4?-23:23);
            string diagonal=$"{names[5]}{names[7]}";d.Line(b.Screen[names[5].ToString()],b.Screen[names[7].ToString()],true);b.Face(diagonal);
            b.NumericUnit($"LengthOfLine({names[0]}{names[1]})",a,"cm","front lower edge",new(245+(float)a*scale/2,640));
            if(!cube)b.SymbolUnit($"LengthOfLine({names[0]}{names[4]})","z",h,"cm","left vertical edge",new(188,590-(float)h*scale/2));
            b.RelationEvidence.Add(new{kind="polyhedral_vertex_correspondence",entity=$"{(cube?"Cube":"Cuboid")}({names})",first_boundary=names[..4],second_boundary=names[4..],
                paired_edges=Enumerable.Range(0,4).Select(i=>$"{names[i]}{names[i+4]}").ToArray(),faces=PolyhedralTopology.BoxFaces(names),source="actual labelled vertex positions; never alphabetical sorting"});
            if(language)b.Prose.Add("The solid is a "+(cube?"cube":"rectangular cuboid")+"; its vertices are labelled in the diagram.");break;
        }
        case "triangular_prism_altitude":
        {
            double a=3*u,H=4*u,depth=(6+k)*u;
            b.P("A",new(-a,0,0),new(245,555));b.P("B",new(a,0,0),new(505,555));b.P("C",new(0,0,H),new(375,300));
            b.P("D",new(-a,depth,0),new(425,475));b.P("E",new(a,depth,0),new(685,475));b.P("F",new(0,depth,H),new(555,220));b.P("M",new(0,0,0),new(375,555));
            Tri(b,"ABC","DEF","U","V");
            d.Polygon([b.Screen["A"],b.Screen["C"],b.Screen["F"],b.Screen["D"]],Color.FromArgb(245,245,245));
            d.Polygon([b.Screen["B"],b.Screen["C"],b.Screen["F"],b.Screen["E"]],Color.FromArgb(235,235,235));d.Polygon([b.Screen["A"],b.Screen["B"],b.Screen["C"]],Color.White);
            d.Line(b.Screen["D"],b.Screen["E"],true);d.Line(b.Screen["A"],b.Screen["D"],true);d.Line(b.Screen["C"],b.Screen["M"],true);d.Right(b.Screen["M"],b.Screen["B"],b.Screen["C"]);
            b.C("Collinear(AMB)");b.Face("CM");b.Fact("IsAltitudeOfTriangle(CM,CAB)");
            Tick(d,b.Screen["A"],b.Screen["C"]);Tick(d,b.Screen["B"],b.Screen["C"]);b.Fact("IsoscelesTriangle(CAB)");
            foreach(string n in new[]{"A","B","C","D","E","F","M"})b.VisibleName(n,n is "A" or "D"?-20:20,n is "A" or "B" or "M"?24:-22);
            b.SymbolUnit("HeightOfTriangle(CAB)","h",H,"cm","front triangle altitude",new(335,435));
            b.NumericUnit("LengthOfLine(AB)",2*a,"cm","front triangle base",new(375,615));
            b.NumericUnit("HeightOfTriangularPrism(ABC,DEF)",depth,"cm","prism extrusion depth",new(635,565));
            if(language)b.Prose.Add("This is a right triangular prism. The ticks mark two equal sides of its triangular face.");break;
        }
        case "coplanar_segments":
        {
            // Scale cancels in the projection. Tenths offered only 45 distinct
            // marked drawings, exhausted by historical PNG exclusions. Sample
            // finer physical lengths while preserving exact marked equality.
            bool marked=k%2==1;double ab=rng.Next(600,1050)/100.0*u,cd=marked?ab:rng.Next(200,490)/100.0*u;
            double offsetX=rng.Next(150,351)/100.0*u,offsetY=rng.Next(450,751)/100.0*u;
            PointF Q(double x,double y)=>new(260+(float)(x+.25*y)*24/(float)u,545-(float)(y+.2*x)*25/(float)u);
            d.Polygon([new(160,220),new(775,175),new(860,575),new(215,625)],Color.FromArgb(199,234,235));
            b.P("A",new(0,0,0),Q(0,0));b.P("B",new(ab,0,0),Q(ab,0));b.P("C",new(offsetX,offsetY,0),Q(offsetX,offsetY));b.P("D",new(offsetX+cd,offsetY,0),Q(offsetX+cd,offsetY));
            foreach(string e in new[]{"AB","CD"}){d.Line(b.Screen[e[..1]],b.Screen[e[1..]]);b.Face(e);}
            foreach(string n in new[]{"A","B","C","D"})b.VisibleName(n,0,-24);b.C("Coplanar(U,ABCD)");b.Fact("Plane(U)");
            if(marked){Tick(d,b.Screen["A"],b.Screen["B"]);Tick(d,b.Screen["C"],b.Screen["D"]);b.Fact("Equal(LengthOfLine(AB),LengthOfLine(CD))");b.RelationEvidence.Add(new{clause="Equal(LengthOfLine(AB),LengthOfLine(CD))",evidence="matching length ticks"});}
            if(language)b.Prose.Add("The labelled segments lie in the same plane.");break;
        }
        case "cylinders_before_after":
        {
            double h=(8+k)*u,r=(2+k%2)*u;float drawnH=rng.Next(230,330),drawnR=rng.Next(50,76);string[] ns=["A","B","C","D","E","F"];float[] cx=[170,385,745];
            for(int i=0;i<3;i++){double radius=i==2?2*r:r;b.Cylinder(ns[2*i],ns[2*i+1],radius,h,"depicted cylinder "+(i+1));b.Points[ns[2*i]]=new(i*15*u,0,0);b.Points[ns[2*i+1]]=new(i*15*u,0,h);Cyl(d,cx[i],260,i==2?drawnR*1.8f:drawnR,drawnH);}
            d.Line(new(500,410),new(565,410));d.Line(new(550,398),new(565,410));d.Line(new(550,422),new(565,410));
            b.Prose.Add("The three cylinders have the same height. The two cylinders on the left have equal base radii.");
            foreach(string c in new[]{"Equal(HeightOfCylinder(A,B),HeightOfCylinder(C,D))","Equal(HeightOfCylinder(A,B),HeightOfCylinder(E,F))","Equal(RadiusOfCircle(A),RadiusOfCircle(C))"})b.Fact(c,"text_cdl");
            break;
        }
        default:throw new ArgumentException(family);
        }
        if(b.Prose.Count>0)d.Prose(string.Join(' ',b.Prose));
        return b;
    }

    public static void RunCompletion(string[] args)
    {
        string Opt(string n,string fallback){int i=Array.IndexOf(args,n);return i<0?fallback:args[i+1];}
        string root=Path.GetFullPath(Opt("--output","TaskGeoCDL/review_completion_20261021_v1"));
        if(Directory.Exists(root)&&Directory.EnumerateFileSystemEntries(root).Any())throw new IOException("Refusing nonempty output");
        bool halfOnly=args.Contains("--half-cylinder-review");
        bool obliqueOnly=args.Contains("--oblique-cylinder-review");
        bool threeCylinderOnly=args.Contains("--three-cylinder-dimension-review");
        int per=int.Parse(Opt("--per-family",halfOnly?"8":obliqueOnly||threeCylinderOnly?"16":"20")),seed=int.Parse(Opt("--seed","2026102194"));if(per<(halfOnly||obliqueOnly||threeCylinderOnly?8:4))throw new ArgumentException("Use at least four variants, or eight for the cylinder variant reviews");
        Directory.CreateDirectory(root);foreach(string part in new[]{"images","cdl","records","exports"})Directory.CreateDirectory(Path.Combine(root,part));
        string[] families=CompletionFamilies.Concat(["cone_in_cylinder","triangular_prism_bindings","water_pour","water_reorientation","liquid_cones","cuboid_cylinder_hole","two_spheres_cylinder","three_quarter_cylinder"]).ToArray();
        if(args.Contains("--family"))families=Opt("--family","").Split(',');
        if(halfOnly)families=["half_cylinder_diameter","half_cylinder_radius"];
        if(obliqueOnly)families=[ObliqueCylinderFamily];
        if(threeCylinderOnly)families=[ThreeCylinderDimensionFamily];
        Program.Write(Path.Combine(root,"protocol.json"),new{schema_version=RepairContract.SchemaVersion,instruction=DatasetV15Policy.Instruction,families,per_family=per,seed,review_only=true,training_performed=false,paired_half_cylinder=halfOnly,source_policy="Independent synthetic scenes, no benchmark image or gold labels used; matched physical geometry in paired review previews only",source_sha256=new[]{"TaskGeoCDL/HilbertDatasetV15/ReviewCompletion.cs","TaskGeoCDL/HilbertDatasetV15/HalfCylinderVariants.cs","TaskGeoCDL/HilbertDatasetV15/SparseCylinderInSphere.cs","TaskGeoCDL/HilbertDatasetV15/ObliqueCylinderVariants.cs","TaskGeoCDL/HilbertDatasetV15/ThreeCylinderDimensionVariants.cs","TaskGeoCDL/HilbertDatasetV15/NamedBoxVariants.cs","TaskGeoCDL/HilbertDatasetV15/PolyhedralTopology.cs","TaskGeoCDL/HilbertDatasetV15/FocusedRepairs.cs","TaskGeoCDL/HilbertDatasetV15/DatasetV15Policy.cs","TaskGeoCDL/HilbertDatasetV15/DatasetScheduleChecks.cs","TaskGeoCDL/HilbertDatasetV15/FocusedV13.cs","TaskGeoCDL/HilbertDatasetV15/FullProgram.cs","TaskGeoCDL/HilbertDatasetV15/HourglassPrism.cs","TaskGeoCDL/HilbertDatasetV15/CuboidInvertedPyramid.cs","TaskGeoCDL/HilbertDatasetV15/RepairContract.cs","evaluate/taskgeocdl_extended_v9/schema.py","evaluate/taskgeocdl_extended_v8/schema.py"}.ToDictionary(p=>p,p=>Program.Hash(File.ReadAllBytes(p)))});
        using var manifest=new StreamWriter(Path.Combine(root,"manifest.jsonl"),false,new UTF8Encoding(false));
        using var parser=new StreamWriter(Path.Combine(root,"exports/review.parser.jsonl"),false,new UTF8Encoding(false));
        using var messages=new StreamWriter(Path.Combine(root,"exports/review.messages.jsonl"),false,new UTF8Encoding(false));
        int index=0;var rejects=new Dictionary<string,int>();var hashes=new HashSet<string>();
        foreach(string family in families)for(int i=0;i<per;i++){
            bool done=false;int variant=i%AnnotationVariantCount(family);bool language=(obliqueOnly||threeCylinderOnly)?i>=8:NeedsLanguage(family)||family=="cylinders_before_after"||i%5==4&&AllowsLanguage(family);
            if(family=="two_spheres_cylinder"&&language)variant|=1;
            for(int attempt=0;attempt<500&&!done;attempt++)try{
                int sampleSeed=unchecked(seed+(halfOnly?i:index)*1009+attempt*9719);using var b=CompletionFamilies.Contains(family)?MakeCompletion(family,variant,sampleSeed,language):Make(family,variant,sampleSeed,language);
                byte[] png=b.S.D.Finish();string ih=Hash(png);if(!hashes.Add(ih))throw new InvalidDataException("duplicate image");
                var target=RepairContract.Target(b.S.Target.ToDictionary(x=>x.Key,x=>x.Value.ToArray()));
                string id=$"review_completion_{index+1:00000}",ip=$"images/{id}.png",cp=$"cdl/{id}.json",rp=$"records/{id}.json",text=JsonSerializer.Serialize(target,Json);
                object payload=new{schema="focused_v15",family,annotation_variant=variant,prose=string.Join(' ',b.Prose),geometry_audit_only=b.S.Geometry,points_audit_only=b.Points,bindings_audit_only=b.Bindings,roles_audit_only=b.Roles,variables_audit_only=b.Variables,label_boxes_audit_only=b.S.D.Labels,dimension_spans_audit_only=b.Spans,visible_names_audit_only=b.VisibleNames,relation_evidence_audit_only=b.RelationEvidence};
                File.WriteAllBytes(Path.Combine(root,ip),png);Write(Path.Combine(root,cp),target);
                Write(Path.Combine(root,rp),new{id,family,variant,image_path=ip,cdl_path=cp,target_cdl=target,image_sha256=ih,target_sha256=Program.HashText(text),payload});
                manifest.WriteLine(JsonSerializer.Serialize(new{id,family,variant,image_path=ip,cdl_path=cp,record_path=rp,image_sha256=ih},Json));
                parser.WriteLine(JsonSerializer.Serialize(new{id,image_path=ip,instruction=DatasetV15Policy.Instruction,target_text=text,target_cdl=target},Json));
                messages.WriteLine(JsonSerializer.Serialize(new{id,images=new[]{ip},messages=new[]{new{role="user",content="<image>\n"+DatasetV15Policy.Instruction},new{role="assistant",content=text}}},Json));
                done=true;index++;
            }catch(InvalidDataException e){rejects[e.Message]=rejects.GetValueOrDefault(e.Message)+1;}
            if(!done){Write(Path.Combine(root,"generation_failure.json"),new{family,variant,index,rejects});throw new InvalidDataException("Completion variants exhausted: "+family+"/"+variant);}
            if(i==per-1)Console.WriteLine($"Generated {index}: {family}");
        }
        Write(Path.Combine(root,"generation_summary.json"),new{count=index,family_count=families.Length,status="GENERATED_AUDIT_PENDING",rejects});
    }
}
