namespace AiryView;

internal sealed record ShapePreset(string Kind, string Name, string Group, bool Closed = true);

/// <summary>ギャラリー、編集、画像・PDF保存で共有する、線幅を付ける前の輪郭。</summary>
internal static class ShapeCatalog
{
    private sealed record Definition(Func<double, Geometry> Build, bool Adjustable, int QuarterTurns, bool Mirror);
    private static readonly Dictionary<string, Definition> Definitions = new(StringComparer.Ordinal);
    internal static IReadOnlyList<ShapePreset> All { get; }

    static ShapeCatalog()
    {
        var list = new List<ShapePreset>();
        var group = "四角形";

        void Register(string kind, string name, Func<double, Geometry> build, bool adjustable,
            bool closed = true, int turn = 0, bool mirror = false)
        {
            var preset = new ShapePreset(kind, name, group, closed);
            Definitions.Add(kind, new(build, adjustable, turn, mirror));
            list.Add(preset);
        }
        void Shape(string kind, string name, string data, bool closed = true, int turn = 0, bool mirror = false)
        {
            var geometry = Path(data);
            geometry.Freeze();
            Register(kind, name, _ => geometry, false, closed, turn, mirror);
        }
        void Adjust(string kind, string name, Func<double, Geometry> build, int turn = 0, bool mirror = false)
            => Register(kind, name, build, true, true, turn, mirror);
        void Regular(string kind, string name, int count)
            => Register(kind, name, _ => Radial(count, 1), false);

        Shape("rectangle", "長方形", Box);
        Adjust("roundRect", "角丸四角形", a => new RectangleGeometry(Unit, 50 * a, 50 * a));
        Adjust("snip1Rect", "1 つの角を切り取った四角形", a => CutCorners(a, 2, 0));
        Adjust("snip2SameRect", "上の 2 つの角を切り取った四角形", a => CutCorners(a, 3, 0));
        Adjust("snip2DiagRect", "対角を切り取った四角形", a => CutCorners(a, 10, 0));
        Adjust("snipRoundRect", "角を丸めて切り取った四角形", a => CutCorners(a, 2, 1));
        Adjust("round1Rect", "1 つの角を丸めた四角形", a => CutCorners(a, 0, 2));
        Adjust("round2SameRect", "上の 2 つの角を丸めた四角形", a => CutCorners(a, 0, 3));
        Adjust("round2DiagRect", "対角を丸めた四角形", a => CutCorners(a, 0, 10));

        group = "基本図形";
        Register("ellipse", "楕円", _ => new EllipseGeometry(Unit), false);
        Adjust("triangle", "二等辺三角形", a => Polygon(0,100, 100*a,0, 100,100));
        Shape("rtTriangle", "直角三角形", "M0,0 V100 H100 Z");
        Adjust("parallelogram", "平行四辺形", a => Polygon(50*a,0, 100,0, 100-50*a,100, 0,100));
        Adjust("trapezoid", "台形", a => Polygon(48*a,0, 100-48*a,0, 100,100, 0,100));
        Shape("diamond", "ひし形", Diamond);
        Regular("pentagon", "五角形", 5);
        Regular("hexagon", "六角形", 6);
        Regular("heptagon", "七角形", 7);
        Regular("octagon", "八角形", 8);
        Regular("decagon", "十角形", 10);
        Regular("dodecagon", "十二角形", 12);
        Shape("pie", "円グラフ", "M50,50 V0 A50,50 0 1 0 100,50 Z");
        Shape("chord", "弦", "M50,0 A50,50 0 1 0 100,50 Z");
        Shape("teardrop", "涙形", "M100,0 V50 A50,50 0 1 1 50,0 Z");
        Adjust("frame", "額縁", a => Frame(4 + a*40));
        Adjust("halfFrame", "半額縁", a => Polygon(0,0, 100,0, 96-38*a,4+38*a, 4+38*a,4+38*a, 4+38*a,96-38*a, 0,100));
        Adjust("corner", "L 字", a => Polygon(0,0, 8+50*a,0, 8+50*a,92-50*a, 100,92-50*a, 100,100, 0,100));
        Adjust("diagStripe", "斜め縞", a => Polygon(0,90-80*a, 90-80*a,0, 100,0, 0,100));
        Adjust("plus", "十字形", a => Cross(4 + a*38));
        Shape("plaque", "プラーク", "M20,0 H80 Q80,20 100,20 V80 Q80,80 80,100 H20 Q20,80 0,80 V20 Q20,20 20,0 Z");
        Shape("can", "円柱", Cylinder);
        Shape("cube", "直方体", "M0,26 L26,0 H100 V74 L74,100 H0 Z M0,26 H74 L100,0 M74,26 V100");
        Shape("bevel", "面取り", Box + " M0,0 L20,20 H80 L100,0 M0,100 L20,80 H80 L100,100 M20,20 V80 M80,20 V80");
        Adjust("donut", "ドーナツ", a => Frame(4 + a*40, true));
        Shape("noSmoking", "禁止", Circle + " M20,30 A36,36 0 0 0 70,80 Z M30,20 A36,36 0 0 1 80,70 Z");
        Shape("blockArc", "円弧のブロック", "M0,50 A50,50 0 0 1 100,50 H77 A27,27 0 0 0 23,50 Z");
        Shape("foldedCorner", "メモ", "M0,0 H100 V74 L74,100 H0 Z M74,100 L70,70 L100,74");
        Shape("smileyFace", "スマイル", Circle + " M25,66 Q50,93 75,66 M29,35 a4,6 0 1 1 8,0 a4,6 0 1 1 -8,0 M63,35 a4,6 0 1 1 8,0 a4,6 0 1 1 -8,0");
        Shape("heart", "ハート", "M50,100 C39,86 0,59 0,29 C0,-3 31,-9 50,16 C69,-9 100,-3 100,29 C100,59 61,86 50,100 Z");
        Shape("lightningBolt", "稲妻", "M12,0 H58 L100,45 H70 L99,100 L30,46 H51 Z");
        Shape("sun", "太陽", "M50,24 A26,26 0 1 0 50,76 A26,26 0 1 0 50,24 Z M50,0 L42,18 H58 Z M0,50 L18,42 V58 Z M100,50 L82,42 V58 Z M50,100 L42,82 H58 Z M14,14 L22,34 L34,22 Z M86,14 L78,34 L66,22 Z M14,86 L22,66 L34,78 Z M86,86 L78,66 L66,78 Z");
        Shape("moon", "月", "M100,0 C-33,0 -33,100 100,100 C36,90 36,10 100,0 Z");
        Shape("cloud", "雲", Cloud);
        Shape("arc", "円弧", "M0,0 A100,100 0 0 1 100,100", false);
        const string bracket = "M16,0 H10 Q0,0 0,10 V90 Q0,100 10,100 H16";
        const string brace = "M22,0 Q11,0 11,12 V38 Q11,50 0,50 Q11,50 11,62 V88 Q11,100 22,100";
        Shape("bracketPair", "大かっこ", bracket + " M84,0 H90 Q100,0 100,10 V90 Q100,100 90,100 H84", false);
        Shape("bracePair", "中かっこ", brace + " M78,0 Q89,0 89,12 V38 Q89,50 100,50 Q89,50 89,62 V88 Q89,100 78,100", false);
        Shape("leftBracket", "左大かっこ", bracket, false);
        Shape("rightBracket", "右大かっこ", bracket, false, mirror:true);
        Shape("leftBrace", "左中かっこ", brace, false);
        Shape("rightBrace", "右中かっこ", brace, false, mirror:true);

        group = "ブロック矢印";
        Adjust("rightArrow", "右矢印", a => Arrow(a));
        Adjust("leftArrow", "左矢印", a => Arrow(a), 2);
        Adjust("upArrow", "上矢印", a => Arrow(a), 3);
        Adjust("downArrow", "下矢印", a => Arrow(a), 1);
        Adjust("leftRightArrow", "左右矢印", a => Arrow(a, true));
        Adjust("upDownArrow", "上下矢印", a => Arrow(a, true), 1);
        Adjust("quadArrow", "十字矢印", a => MultiArrow(a, true));
        Adjust("leftRightUpArrow", "三方向矢印", a => MultiArrow(a, false));
        Shape("bentArrow", "屈折矢印", "M0,100 V50 Q0,13 36,13 H70 V0 L100,26 70,52 V39 H39 Q26,39 26,54 V100 Z");
        Shape("uturnArrow", "U ターン矢印", "M0,100 V42 A42,42 0 0 1 84,42 V54 H100 L72,84 44,54 H60 V42 A18,18 0 0 0 24,42 V100 Z");
        Shape("leftUpArrow", "左上矢印", "M0,74 L28,48 V62 H62 V28 H48 L74,0 100,28 H86 V86 H28 V100 Z");
        Shape("bentUpArrow", "上折れ矢印", "M0,74 H62 V32 H46 L73,0 100,32 H85 V100 H0 Z");
        const string curved = "M0,100 V48 C0,-16 84,-16 84,48 V66 H100 L72,100 44,66 H60 V48 C60,14 26,14 26,48 V100 Z M0,100 C2,47 4,12 43,0 M0,100 L26,84";
        Shape("curvedRightArrow", "右カーブ矢印", curved, turn:3, mirror:true);
        Shape("curvedLeftArrow", "左カーブ矢印", curved, turn:1);
        Shape("curvedUpArrow", "上カーブ矢印", curved, turn:2);
        Shape("curvedDownArrow", "下カーブ矢印", curved);
        Adjust("stripedRightArrow", "ストライプ矢印", a => Arrow(a, striped:true));
        Adjust("notchedRightArrow", "V 字形矢印", a => Arrow(a, notched:true));
        Adjust("homePlate", "五角形矢印", a => Polygon(0,0, 95-60*a,0, 100,50, 95-60*a,100, 0,100));
        Adjust("chevron", "山形", a => Polygon(0,0, 95-50*a,0, 100,50, 95-50*a,100, 0,100, 5+50*a,50));
        Adjust("rightArrowCallout", "右矢印吹き出し", a => ArrowBubble(a));
        Adjust("leftArrowCallout", "左矢印吹き出し", a => ArrowBubble(a), 2);
        Adjust("downArrowCallout", "下矢印吹き出し", a => ArrowBubble(a), 1);
        Adjust("upArrowCallout", "上矢印吹き出し", a => ArrowBubble(a), 3);
        Adjust("leftRightArrowCallout", "左右矢印吹き出し", a => ArrowBubble(a, true));
        Adjust("quadArrowCallout", "十字矢印吹き出し", a => MultiArrow(a, true, true));
        Shape("circularArrow", "環状矢印", "M16,100 A49,56 0 1 1 91,72 L100,78 68,90 66,56 74,61 A30,36 0 1 0 31,85 Z");

        group = "数式図形";
        Adjust("mathPlus", "加算", a => Cross(3 + a*20));
        Adjust("mathMinus", "減算", a => Polygon(0,47-20*a, 100,47-20*a, 100,53+20*a, 0,53+20*a));
        Shape("mathMultiply", "乗算", "M0,14 L14,0 50,36 86,0 100,14 64,50 100,86 86,100 50,64 14,100 0,86 36,50 Z");
        Shape("mathDivide", "除算", "M0,40 H100 V60 H0 Z M40,14 A10,10 0 1 0 60,14 A10,10 0 1 0 40,14 Z M40,86 A10,10 0 1 0 60,86 A10,10 0 1 0 40,86 Z");
        Shape("mathEqual", "等号", "M0,20 H100 V40 H0 Z M0,60 H100 V80 H0 Z");
        Shape("mathNotEqual", "不等号", "M0,20 H56 L68,0 80,6 71,20 H100 V40 H59 L47,60 H100 V80 H35 L23,100 11,94 20,80 H0 V60 H32 L44,40 H0 Z");

        group = "フローチャート";
        Shape("flowChartProcess", "処理", Box);
        Shape("flowChartAlternateProcess", "代替処理", "M16,0 H84 Q100,0 100,16 V84 Q100,100 84,100 H16 Q0,100 0,84 V16 Q0,0 16,0 Z");
        Shape("flowChartDecision", "判断", Diamond);
        Shape("flowChartInputOutput", "データ", "M24,0 H100 L76,100 H0 Z");
        Shape("flowChartPredefinedProcess", "定義済み処理", Box + " M16,0 V100 M84,0 V100");
        Shape("flowChartInternalStorage", "内部記憶", Box + " M16,0 V100 M0,20 H100");
        const string document = "M0,0 H100 V80 C65,50 35,124 0,88 Z";
        Shape("flowChartDocument", "書類", document);
        Shape("flowChartMultidocument", "複数書類", "M0,22 H11 V11 H22 V0 H100 V67 L89,66 V77 L78,76 V87 C52,64 28,118 0,93 Z M11,22 H78 V76 M22,11 H89 V66");
        Shape("flowChartTerminator", "端子", "M25,0 H75 A25,50 0 0 1 75,100 H25 A25,50 0 0 1 25,0 Z");
        Shape("flowChartPreparation", "準備", "M24,0 H76 L100,50 76,100 H24 L0,50 Z");
        Shape("flowChartManualInput", "手操作入力", "M0,32 L100,0 V100 H0 Z");
        Shape("flowChartManualOperation", "手作業", "M0,0 H100 L76,100 H24 Z");
        Shape("flowChartConnector", "結合子", Circle);
        Shape("flowChartOffpageConnector", "他ページ結合子", "M0,0 H100 V72 L50,100 0,72 Z");
        Shape("flowChartPunchedCard", "カード", "M0,26 L26,0 H100 V100 H0 Z");
        Shape("flowChartPunchedTape", "せん孔テープ", "M0,14 C34,49 64,-21 100,14 V86 C64,51 34,121 0,86 Z");
        Shape("flowChartSummingJunction", "和接合", Circle + " M14.645,14.645 L85.355,85.355 M14.645,85.355 L85.355,14.645");
        Shape("flowChartOr", "論理和", Circle + " M0,50 H100 M50,0 V100");
        Shape("flowChartCollate", "照合", "M0,0 H100 L0,100 H100 Z");
        Shape("flowChartSort", "分類", Diamond + " M0,50 H100");
        Shape("flowChartExtract", "取出し", "M0,100 L50,0 100,100 Z");
        Shape("flowChartMerge", "組合せ", "M0,0 H100 L50,100 Z");
        Shape("flowChartOnlineStorage", "記憶データ", "M28,0 H100 C64,6 64,94 100,100 H28 A28,50 0 0 1 28,0 Z");
        Shape("flowChartDelay", "延期", "M0,0 H50 A50,50 0 0 1 50,100 H0 Z");
        Shape("flowChartMagneticTape", "順次アクセス記憶", "M50,100 A50,50 0 1 1 88,82 H100 V100 Z");
        Shape("flowChartMagneticDisk", "磁気ディスク", Cylinder);
        Shape("flowChartMagneticDrum", "直接アクセス記憶", Cylinder, turn:1);
        Shape("flowChartDisplay", "表示", "M0,50 L28,0 H72 C110,0 110,100 72,100 H28 Z");

        group = "星とリボン";
        Shape("irregularSeal1", "爆発 1", "M0,21 L28,34 27,5 46,24 62,0 66,24 95,13 78,39 100,47 81,60 100,90 65,73 64,100 47,80 28,97 32,71 0,77 21,53 Z");
        Shape("irregularSeal2", "爆発 2", "M0,47 L26,41 7,15 37,27 47,0 58,24 87,6 75,34 100,39 76,53 97,79 63,69 68,100 46,74 12,98 27,66 0,68 18,55 Z");
        foreach (int n in new[] { 4, 5, 6, 7, 8, 10, 12, 16, 24, 32 })
        {
            double initial = n switch { 4 => .27, 5 => .4, 6 => .57, 7 => .6, 8 => .72, 10 => .78, _ => .8 };
            Adjust("star" + n, $"星 {n}", a => Radial(n, a < .5 ? .08 + 2*a*(initial-.08) : initial + (2*a-1)*(.96-initial)));
        }
        const string arch = "M0,55 L20,41 V12 Q50,-12 80,12 V41 L100,55 91,71 100,100 Q87,90 70,83 V65 Q50,52 30,65 V83 Q13,90 0,100 L9,71 Z M20,41 V70 L30,83 M80,41 V70 L70,83 M20,70 L30,65 M70,65 L80,70";
        Shape("ribbon2", "リボン 上", "M0,28 H24 V0 H76 V28 H100 L89,64 100,100 H80 V72 H20 V100 H0 L11,64 Z M24,28 V72 M76,28 V72 M20,100 L34,72 M80,100 L66,72");
        Shape("ribbon", "リボン 下", "M0,28 H24 V0 H76 V28 H100 L89,64 100,100 H80 V72 H20 V100 H0 L11,64 Z M24,28 V72 M76,28 V72 M20,100 L34,72 M80,100 L66,72", turn:2);
        Shape("ellipseRibbon2", "上カーブリボン", arch);
        Shape("ellipseRibbon", "下カーブリボン", arch, turn:2);
        const string scroll = "M26,0 H88 Q100,0 100,12 V24 H86 V88 Q86,100 74,100 H12 Q0,100 0,88 V76 H14 V12 Q14,0 26,0 Z M14,76 H28 V88 Q28,100 12,100 M28,88 H14 V76 M86,24 H72 V12 Q72,0 88,0 M72,12 H86 V24";
        Shape("verticalScroll", "縦巻き", scroll);
        Shape("horizontalScroll", "横巻き", scroll, turn:1);
        Shape("wave", "波", "M0,16 C32,-36 68,68 100,16 V84 C68,136 32,32 0,84 Z");
        Shape("doubleWave", "二重波", "M0,16 C17,-36 33,68 50,16 S83,68 100,16 V84 C83,136 67,32 50,84 S17,32 0,84 Z");

        group = "吹き出し";
        Adjust("wedgeRectCallout", "四角形吹き出し", a => Wedge(a, false));
        Adjust("wedgeRoundRectCallout", "角丸四角形吹き出し", a => Wedge(a, true));
        Adjust("wedgeEllipseCallout", "円形吹き出し", OvalBubble);
        Shape("cloudCallout", "雲形吹き出し", "M26,67 C4,72 -10,43 10,33 C0,15 19,1 33,11 C48,-6 65,0 71,8 C91,-1 108,20 94,36 C110,60 85,77 71,66 C56,83 32,78 26,67 Z M15,80 a6,6 0 1 0 12,0 a6,6 0 1 0 -12,0 Z M3,96 a4,4 0 1 0 8,0 a4,4 0 1 0 -8,0 Z");
        foreach (var (prefix, name, frame, accent) in new[]
        {
            ("borderCallout", "線吹き出し（枠あり）", true, false),
            ("accentCallout", "線吹き出し（強調線）", false, true),
            ("callout", "線吹き出し（枠なし）", false, false),
            ("accentBorderCallout", "線吹き出し（強調線と枠）", true, true)
        })
        {
            for (int i = 1; i <= 3; i++)
            {
                int bends = i;
                Register(prefix + i, name + " " + i, _ => LineBubble(bends, frame, accent), false);
            }
        }
        All = list.AsReadOnly();
    }

    internal static bool Adjustable(string kind) => Definitions.TryGetValue(kind, out var definition) && definition.Adjustable;

    internal static Geometry Create(string kind, Rect bounds, double adjustment = .5)
    {
        if (bounds.IsEmpty || bounds.Width <= 0 || bounds.Height <= 0) return Geometry.Empty;
        var spec = Definitions[kind];
        double a = double.IsFinite(adjustment) ? Math.Clamp(adjustment, 0, 1) : .5;
        // 元の形を共有し、外側の回転を後から加えても配置と寸法が消えないようにする。
        var shape = spec.Build(a);
        var transform = Matrix.Identity;
        if (spec.Mirror) transform.ScaleAt(-1, 1, 50, 50);
        if (spec.QuarterTurns != 0) transform.RotateAt(90 * spec.QuarterTurns, 50, 50);
        var source = kind.StartsWith("math", StringComparison.Ordinal) ? Unit : shape.Bounds;
        source = new MatrixTransform(transform).TransformBounds(source);
        transform.Translate(-source.Left, -source.Top);
        transform.Scale(bounds.Width / source.Width, bounds.Height / source.Height);
        transform.Translate(bounds.X, bounds.Y);
        var sized = new GeometryGroup { Transform = new MatrixTransform(transform), Children = { shape } };
        return new GeometryGroup { Children = { sized } };
    }

    private const string Box = "M0,0 H100 V100 H0 Z";
    private const string Diamond = "M50,0 L100,50 50,100 0,50 Z";
    private const string Circle = "M50,0 A50,50 0 1 0 50,100 A50,50 0 1 0 50,0 Z";
    private const string Cylinder = "M0,16 A50,16 0 0 1 100,16 V84 A50,16 0 0 1 0,84 Z M0,16 A50,16 0 0 0 100,16";
    private const string Cloud = "M20,83 C0,87 -7,58 8,47 C-3,30 13,7 34,14 C43,-4 62,-2 72,9 C92,0 110,22 95,40 C110,64 92,96 75,87 C55,107 36,103 20,83 Z M8,47 Q12,42 20,44 M34,14 Q42,15 43,25 M72,9 Q79,14 77,21 M95,40 Q90,34 84,34 M75,87 Q68,84 68,77 M20,83 Q18,76 23,71";
    private static readonly Rect Unit = new(0, 0, 100, 100);

    private static PathGeometry Path(string data)
    {
        var geometry = PathGeometry.CreateFromGeometry(Geometry.Parse(data)).Clone();
        // 立体図形の稜線・顔の表情・引き出し線は輪郭にだけ含める。
        foreach (var figure in geometry.Figures)
            if (!figure.IsClosed) figure.IsFilled = false;
        return geometry;
    }

    private static PathGeometry Polygon(params double[] xy)
    {
        var points = new Point[xy.Length / 2];
        for (int i = 0; i < points.Length; i++) points[i] = new Point(xy[2*i], xy[2*i+1]);
        return Polygon(points);
    }

    private static PathGeometry Polygon(Point[] points)
    {
        var figure = new PathFigure { StartPoint = points[0], IsClosed = true };
        var edges = new PolyLineSegment();
        for (int i = 1; i < points.Length; i++) edges.Points.Add(points[i]);
        figure.Segments.Add(edges);
        return new PathGeometry([figure]);
    }

    private static PathGeometry Radial(int count, double insideRatio)
    {
        bool star = insideRatio < 1;
        var points = new Point[star ? count * 2 : count];
        // 偶数角形は上辺を水平にする。
        double start = -Math.PI / 2 + (!star && count % 2 == 0 ? Math.PI / count : 0);
        for (int i = 0; i < points.Length; i++)
        {
            double angle = start + Math.Tau * i / points.Length;
            double radius = star && i % 2 == 1 ? 50 * insideRatio : 50;
            points[i] = new Point(50 + radius * Math.Cos(angle), 50 + radius * Math.Sin(angle));
        }
        return Polygon(points);
    }

    // 各ビットは左上から時計回りに 1, 2, 4, 8。
    private static Geometry CutCorners(double a, int snip, int round)
    {
        Point[] corners = [new(0, 0), new(100, 0), new(100, 100), new(0, 100)];
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        for (int i = 0; i < corners.Length; i++)
        {
            int bit = 1 << i;
            Point corner = corners[i];
            double f = ((snip | round) & bit) == 0 ? 0 : .45 * a;
            Point before = corner + (corners[(i + 3) % 4] - corner) * f;
            Point after = corner + (corners[(i + 1) % 4] - corner) * f;
            if (i == 0) context.BeginFigure(before, true, true);
            else context.LineTo(before, true, false);
            if ((round & bit) != 0) context.QuadraticBezierTo(corner, after, true, false);
            else if ((snip & bit) != 0) context.LineTo(after, true, false);
        }
        return geometry;
    }

    private static Geometry Frame(double thickness, bool circle = false)
    {
        Geometry Outline(Rect box) => circle ? new EllipseGeometry(box) : new RectangleGeometry(box);
        var inner = Rect.Inflate(Unit, -thickness, -thickness);
        return new GeometryGroup { FillRule = FillRule.EvenOdd, Children = { Outline(Unit), Outline(inner) } };
    }

    private static Geometry Cross(double halfWidth)
    {
        double l = 50 - halfWidth, r = 50 + halfWidth;
        return Polygon(l,0, r,0, r,l, 100,l, 100,r, r,r, r,100, l,100, l,r, 0,r, 0,l, l,l);
    }

    private static Geometry Arrow(double a, bool both = false, bool striped = false, bool notched = false)
    {
        double top = 46 - 40*a, bottom = 100 - top;
        if (both)
            return Polygon(0,50, 30,0, 30,top, 70,top, 70,0, 100,50, 70,100, 70,bottom, 30,bottom, 30,100);
        double start = striped ? 22 : 0;
        var shaft = Polygon(start,top, 62,top, 62,0, 100,50, 62,100, 62,bottom, start,bottom, notched ? 18 : start,50);
        if (!striped) return shaft;
        return new GeometryGroup
        {
            Children =
            {
                new RectangleGeometry(new Rect(0, top, 5, bottom - top)),
                new RectangleGeometry(new Rect(10, top, 7, bottom - top)),
                shaft
            }
        };
    }

    private static Geometry ArrowBubble(double a, bool both = false)
    {
        double top = 46 - 22*a, bottom = 100 - top;
        if (both)
            return Polygon(0,50, 18,12, 18,top, 28,top, 28,0, 72,0, 72,top, 82,top, 82,12,
                100,50, 82,88, 82,bottom, 72,bottom, 72,100, 28,100, 28,bottom, 18,bottom, 18,88);
        return Polygon(0,0, 60,0, 60,top, 76,top, 76,12, 100,50, 76,88, 76,bottom, 60,bottom, 60,100, 0,100);
    }

    private static Geometry MultiArrow(double a, bool down, bool callout = false)
    {
        double left = 46 - 12*a, right = 100 - left, baseY = callout ? 29 : left;
        Point[] arm = [
            new(left,baseY), new(left,18), new(30,18), new(50,0),
            new(70,18), new(right,18), new(right,baseY)
        ];
        var points = new List<Point>();
        for (int i = 0; i < 4; i++)
        {
            if (i == 2 && !down) continue;
            var rotate = Matrix.Identity;
            rotate.RotateAt(90 * i, 50, 50);
            foreach (var p in arm)
            {
                var next = rotate.Transform(p);
                if (points.Count == 0 || points[^1] != next) points.Add(next);
            }
            if (callout) points.Add(rotate.Transform(new Point(100 - baseY, baseY)));
        }
        if (points[^1] == points[0]) points.RemoveAt(points.Count - 1);
        return Polygon(points.ToArray());
    }

    private static Geometry Wedge(double a, bool rounded)
    {
        double tip = 5 + 90 * a;
        double center = 25 + 50 * a;
        var body = rounded ? "M14,0 H86 Q100,0 100,14 V62 Q100,76 86,76" : "M0,0 H100 V76";
        var end = rounded ? "H14 Q0,76 0,62 V14 Q0,0 14,0 Z" : "H0 Z";
        return Path(body + FormattableString.Invariant($" H{center+10} L{tip},100 {center-10},76 ") + end);
    }

    private static Geometry OvalBubble(double a)
        => Path(FormattableString.Invariant($"M36,78 A50,40 0 1 1 64,78 L{5+90*a},100 Z"));

    private static Geometry LineBubble(int bends, bool frame, bool accent)
    {
        string leader = bends switch
        {
            1 => "M0,100 L34,26",
            2 => "M0,100 L16,26 H34",
            _ => "M0,100 L20,80 V26 H34"
        };
        if (accent) leader += " M26,0 V76";
        var box = Path("M34,0 H100 V76 H34 Z " + leader);
        if (!frame)
        {
            // 枠なしの場合も内部を塗りつぶせるよう、外周は塗りにだけ使う。
            var outline = box.Figures[0];
            outline.IsClosed = false;
            foreach (var segment in outline.Segments) segment.IsStroked = false;
        }
        return box;
    }
}
