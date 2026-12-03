using System.Collections.Generic;
using System.Drawing;

namespace KiCadDesigner.PCB
{
    /// <summary>내장 풋프린트 라이브러리</summary>
    public static class PcbFootprintLibrary
    {
        private static readonly Dictionary<string, PcbFootprint> _db = new();
        internal static readonly string[] BuiltinIds;

        static PcbFootprintLibrary()
        {
            // ── 저항 0603
            Add(R0603());
            Add(R0402());
            Add(C0603());
            Add(C0402());
            Add(SOT23());
            Add(SOP8());
            Add(QFP32());
            Add(DIP8());
            Add(DIP14());
            Add(ConnHeader2());
            Add(ConnHeader4());
            Add(USBMicroB());
            Add(LQFP48());
            Add(TO92());
            Add(TO220());
            BuiltinIds = _db.Keys.ToArray();
        }

        public static PcbFootprint? Get(string libId) =>
            _db.TryGetValue(libId, out var fp) ? Clone(fp) : null;

        internal static void Register(IEnumerable<PcbFootprint> footprints)
        {
            foreach (var footprint in footprints) Add(footprint);
        }

        internal static PcbFootprint? FindForSchematic(string id)
        {
            if (Get(id) is { } registered) return registered;
            var parts = id.Split(':');
            if (parts.Length != 2 || parts.Any(part => string.IsNullOrWhiteSpace(part) ||
                part is "." or ".." || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "KiCad");
            var installed = Directory.Exists(root)
                ? Directory.EnumerateDirectories(root).OrderByDescending(path =>
                    Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version())
                    .Select(path => Path.Combine(path, "share", "kicad", "footprints"))
                : Enumerable.Empty<string>();
            var configured = DesignerSettings.PathValue("KICAD10_FOOTPRINT_DIR");
            var locations = string.IsNullOrWhiteSpace(configured) ? installed : installed.Prepend(configured);
            foreach (var location in locations)
            {
                string candidate = Path.Combine(location, parts[0] + ".pretty", parts[1] + ".kicad_mod");
                if (!File.Exists(candidate)) continue;
                var footprint = PcbFileIo.LoadFootprint(candidate);
                return Clone(footprint);
            }
            return null;
        }

        internal static string GetDescription(string id) => _db.TryGetValue(id, out var footprint) ? footprint.Description : "";

        public static IEnumerable<string> GetAll() => _db.Keys;

        public static IEnumerable<string> GetByCategory(string cat)
        {
            foreach (var k in _db.Keys)
                if (k.StartsWith(cat + ":")) yield return k;
        }

        public static IEnumerable<string> GetCategories()
        {
            var seen = new HashSet<string>();
            foreach (var k in _db.Keys)
            {
                int idx = k.IndexOf(':');
                if (idx > 0) seen.Add(k[..idx]);
            }
            return seen;
        }

        private static void Add(PcbFootprint fp) => _db[fp.LibId] = fp;

        // ── 클론 (배치 시 독립 인스턴스)
        internal static PcbFootprint Clone(PcbFootprint src)
        {
            var fp = new PcbFootprint
            {
                LibId     = src.LibId,
                Reference = src.Reference,
                Value     = src.Value,
                At        = src.At,
                Angle     = src.Angle,
                Layer     = src.Layer,
                NativeDefinition = src.NativeDefinition,
                Datasheet = src.Datasheet, Description = src.Description, ComponentType = src.ComponentType,
                BoardOnly = src.BoardOnly, ExcludePosition = src.ExcludePosition, ExcludeBom = src.ExcludeBom,
                DoNotPopulate = src.DoNotPopulate, Clearance = src.Clearance, Locked = src.Locked,
                MaskMargin = src.MaskMargin, PasteMargin = src.PasteMargin, PasteRatio = src.PasteRatio,
                RekeyNativeIds = src.NativeDefinition != null
            };
            foreach (var pad in src.Pads)
                fp.Pads.Add(new PcbPad
                {
                    Number = pad.Number, At = pad.At,
                    Size = pad.Size, Drill = pad.Drill,
                    Shape = pad.Shape, Type = pad.Type,
                    Net = pad.Net, Angle = pad.Angle, Layers = pad.Layers?.ToArray(),
                    Clearance = pad.Clearance, Locked = pad.Locked, ShapeEdited = pad.ShapeEdited, PadEdited = pad.PadEdited,
                    MaskMargin = pad.MaskMargin, PasteMargin = pad.PasteMargin, PasteRatio = pad.PasteRatio,
                    DrillHeight = pad.DrillHeight, DrillOffset = pad.DrillOffset, RoundRectRatio = pad.RoundRectRatio
                });
            foreach (var item in src.Graphics)
            {
                if (item is PcbGraphicLine line)
                    fp.Graphics.Add(new PcbGraphicLine { Start = line.Start, End = line.End, Width = line.Width, Layer = line.Layer });
                else if (item is PcbGraphicCircle circle)
                    fp.Graphics.Add(new PcbGraphicCircle { Center = circle.Center, Radius = circle.Radius,
                        Width = circle.Width, Layer = circle.Layer, Filled = circle.Filled });
            }
            foreach (var path in src.Graphics.OfType<PcbGraphicPath>())
                fp.Graphics.Add(new PcbGraphicPath { Vertices = path.Vertices.ToArray(), Layer = path.Layer,
                    Definition = path.Definition, Width = path.Width, Filled = path.Filled });
            foreach (var text in src.Texts)
                fp.Texts.Add(new PcbText { Text = text.Text, At = text.At, Angle = text.Angle, Size = text.Size,
                    Layer = text.Layer, Hidden = text.Hidden, Mirrored = text.Mirrored, FootprintField = text.FootprintField,
                    NativeTextIndex = text.NativeTextIndex, Locked = text.Locked, KeepUpright = text.KeepUpright, Knockout = text.Knockout, StyleEdited = text.StyleEdited,
                    TextWidth = text.TextWidth, Thickness = text.Thickness, FontName = text.FontName,
                    Bold = text.Bold, Italic = text.Italic, Horizontal = text.Horizontal, Vertical = text.Vertical });
            return fp;
        }

        // ══════════════════════════════════════════════════════════
        // 패키지 정의
        // ══════════════════════════════════════════════════════════

        // ── 저항 0603 (1.6×0.8mm)
        private static PcbFootprint R0603() => SMD2Pad("Resistor_SMD:R_0603", "R?", "10kΩ",
            padW: 1.0f, padH: 1.2f, pitch: 1.6f, bodyW: 1.6f, bodyH: 0.8f);

        private static PcbFootprint R0402() => SMD2Pad("Resistor_SMD:R_0402", "R?", "10kΩ",
            padW: 0.6f, padH: 0.9f, pitch: 1.0f, bodyW: 1.0f, bodyH: 0.5f);

        private static PcbFootprint C0603() => SMD2Pad("Capacitor_SMD:C_0603", "C?", "100nF",
            padW: 1.0f, padH: 1.2f, pitch: 1.6f, bodyW: 1.6f, bodyH: 0.8f);

        private static PcbFootprint C0402() => SMD2Pad("Capacitor_SMD:C_0402", "C?", "100nF",
            padW: 0.6f, padH: 0.9f, pitch: 1.0f, bodyW: 1.0f, bodyH: 0.5f);

        private static PcbFootprint SMD2Pad(string libId, string refDes, string val,
            float padW, float padH, float pitch, float bodyW, float bodyH)
        {
            var fp = new PcbFootprint { LibId = libId, Reference = refDes, Value = val };
            fp.Pads.Add(new PcbPad { Number = "1", At = new PcbPoint(-pitch / 2, 0),
                Size = new SizeF(padW, padH), Type = PadType.SMD, Shape = PadShape.Rect });
            fp.Pads.Add(new PcbPad { Number = "2", At = new PcbPoint(pitch / 2, 0),
                Size = new SizeF(padW, padH), Type = PadType.SMD, Shape = PadShape.Rect });
            // 실크
            float hw = bodyW / 2 + 0.1f, hh = bodyH / 2 + 0.1f;
            fp.Graphics.AddRange(new PcbItem[]
            {
                new PcbGraphicLine { Start = new(-hw, -hh), End = new(hw, -hh), Layer = PcbLayer.FSilkS, Width = 0.1f },
                new PcbGraphicLine { Start = new(hw, -hh),  End = new(hw,  hh),  Layer = PcbLayer.FSilkS, Width = 0.1f },
                new PcbGraphicLine { Start = new(hw,  hh),  End = new(-hw,  hh), Layer = PcbLayer.FSilkS, Width = 0.1f },
                new PcbGraphicLine { Start = new(-hw,  hh), End = new(-hw, -hh), Layer = PcbLayer.FSilkS, Width = 0.1f },
            });
            return fp;
        }

        // ── SOT-23
        private static PcbFootprint SOT23()
        {
            var fp = new PcbFootprint { LibId = "Package_TO_SOT_SMD:SOT-23", Reference = "Q?", Value = "" };
            float padW = 0.9f, padH = 1.3f;
            fp.Pads.Add(new PcbPad { Number = "1", At = new(-0.95f,  0.95f), Size = new(padW, padH), Type = PadType.SMD, Shape = PadShape.Rect });
            fp.Pads.Add(new PcbPad { Number = "2", At = new( 0.95f,  0.95f), Size = new(padW, padH), Type = PadType.SMD, Shape = PadShape.Rect });
            fp.Pads.Add(new PcbPad { Number = "3", At = new( 0f,    -0.95f), Size = new(padW, padH), Type = PadType.SMD, Shape = PadShape.Rect });
            // 실크 삼각형
            fp.Graphics.AddRange(new PcbItem[]
            {
                new PcbGraphicLine { Start = new(-1.4f,-1.6f), End = new( 1.4f,-1.6f), Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new(-1.4f,-1.6f), End = new(-1.4f, 1.6f), Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new( 1.4f,-1.6f), End = new( 1.4f, 1.6f), Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new(-1.4f, 1.6f), End = new( 1.4f, 1.6f), Layer = PcbLayer.FSilkS, Width = 0.12f },
            });
            return fp;
        }

        // ── SOP-8
        private static PcbFootprint SOP8()
        {
            var fp = new PcbFootprint { LibId = "Package_SO:SOIC-8_3.9x4.9mm_P1.27mm", Reference = "U?", Value = "" };
            for (int i = 0; i < 4; i++)
            {
                float y = -1.905f + i * 1.27f;
                fp.Pads.Add(new PcbPad { Number = $"{i+1}", At = new(-2.6f, y),
                    Size = new(1.5f, 0.6f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{8-i}", At = new(2.6f, y),
                    Size = new(1.5f, 0.6f), Type = PadType.SMD, Shape = PadShape.Rect });
            }
            OutlineRect(fp, 2.0f, 2.6f);
            return fp;
        }

        // ── QFP-32 (5mm pitch 0.8mm)
        private static PcbFootprint QFP32()
        {
            var fp = new PcbFootprint { LibId = "Package_QFP:LQFP-32_7x7mm_P0.8mm", Reference = "U?", Value = "" };
            int n = 8;
            float pitch = 0.8f, start = -(n - 1) * pitch / 2f, bodyHalf = 3.5f + 1f;
            for (int i = 0; i < n; i++)
            {
                float p = start + i * pitch;
                fp.Pads.Add(new PcbPad { Number = $"{i+1}",    At = new(-bodyHalf, -p), Size = new(1.5f, 0.4f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+n+1}",  At = new(p, -bodyHalf),  Size = new(0.4f, 1.5f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+2*n+1}",At = new(bodyHalf, p),   Size = new(1.5f, 0.4f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+3*n+1}",At = new(-p, bodyHalf),  Size = new(0.4f, 1.5f), Type = PadType.SMD, Shape = PadShape.Rect });
            }
            OutlineRect(fp, 3.5f, 3.5f);
            return fp;
        }

        // ── LQFP-48
        private static PcbFootprint LQFP48()
        {
            var fp = new PcbFootprint { LibId = "Package_QFP:LQFP-48_7x7mm_P0.5mm", Reference = "U?", Value = "" };
            int n = 12;
            float pitch = 0.5f, start = -(n - 1) * pitch / 2f, bodyHalf = 3.5f + 1.0f;
            for (int i = 0; i < n; i++)
            {
                float p = start + i * pitch;
                fp.Pads.Add(new PcbPad { Number = $"{i+1}",    At = new(-bodyHalf, p),   Size = new(1.5f, 0.3f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+n+1}",  At = new(-p, -bodyHalf),  Size = new(0.3f, 1.5f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+2*n+1}",At = new(bodyHalf, -p),   Size = new(1.5f, 0.3f), Type = PadType.SMD, Shape = PadShape.Rect });
                fp.Pads.Add(new PcbPad { Number = $"{i+3*n+1}",At = new(p, bodyHalf),    Size = new(0.3f, 1.5f), Type = PadType.SMD, Shape = PadShape.Rect });
            }
            OutlineRect(fp, 3.5f, 3.5f);
            return fp;
        }

        // ── DIP-8
        private static PcbFootprint DIP8() => DIPn("Package_DIP:DIP-8_W7.62mm", "U?", 4, 7.62f, 2.54f, 0.8f, 2.54f);
        private static PcbFootprint DIP14() => DIPn("Package_DIP:DIP-14_W7.62mm", "U?", 7, 7.62f, 2.54f, 0.8f, 2.54f);

        private static PcbFootprint DIPn(string libId, string refDes, int halfPins,
            float rowDist, float padSize, float drill, float pitch)
        {
            var fp = new PcbFootprint { LibId = libId, Reference = refDes, Value = "" };
            for (int i = 0; i < halfPins; i++)
            {
                float y = i * pitch;
                fp.Pads.Add(new PcbPad { Number = $"{i+1}", At = new(-rowDist/2, y),
                    Size = new(padSize, padSize), Drill = drill, Type = PadType.Thru, Shape = PadShape.Round });
                fp.Pads.Add(new PcbPad { Number = $"{2*halfPins-i}", At = new(rowDist/2, y),
                    Size = new(padSize, padSize), Drill = drill, Type = PadType.Thru, Shape = PadShape.Round });
            }
            float bh = (halfPins - 1) * pitch / 2f;
            OutlineRect(fp, rowDist / 2f, bh + pitch * 0.5f);
            return fp;
        }

        // ── 커넥터 2핀 헤더
        private static PcbFootprint ConnHeader2()
        {
            var fp = new PcbFootprint { LibId = "Connector_PinHeader_2.54mm:PinHeader_1x02_P2.54mm_Vertical",
                Reference = "J?", Value = "" };
            fp.Pads.Add(new PcbPad { Number = "1", At = new(0, 0),     Size = new(1.7f, 1.7f), Drill = 1.0f, Type = PadType.Thru, Shape = PadShape.Rect });
            fp.Pads.Add(new PcbPad { Number = "2", At = new(0, 2.54f), Size = new(1.7f, 1.7f), Drill = 1.0f, Type = PadType.Thru, Shape = PadShape.Round });
            OutlineRect(fp, 1.0f, 3.3f);
            return fp;
        }

        private static PcbFootprint ConnHeader4()
        {
            var fp = new PcbFootprint { LibId = "Connector_PinHeader_2.54mm:PinHeader_1x04_P2.54mm_Vertical",
                Reference = "J?", Value = "" };
            for (int i = 0; i < 4; i++)
                fp.Pads.Add(new PcbPad { Number = $"{i+1}", At = new(0, i * 2.54f),
                    Size = new(1.7f, 1.7f), Drill = 1.0f, Type = PadType.Thru,
                    Shape = i == 0 ? PadShape.Rect : PadShape.Round });
            OutlineRect(fp, 1.0f, 3 * 2.54f / 2f + 1.5f);
            return fp;
        }

        // ── USB Micro-B
        private static PcbFootprint USBMicroB()
        {
            var fp = new PcbFootprint { LibId = "Connector_USB:USB_Micro-B_Amphenol_10118194", Reference = "J?", Value = "" };
            float[] xs = { -1.6f, -0.8f, 0f, 0.8f, 1.6f };
            for (int i = 0; i < 5; i++)
                fp.Pads.Add(new PcbPad { Number = $"{i+1}", At = new(xs[i], -2.0f),
                    Size = new(0.4f, 1.2f), Type = PadType.SMD, Shape = PadShape.Rect });
            // 고정 패드
            fp.Pads.Add(new PcbPad { Number = "MP", At = new(-2.5f, 0f), Size = new(1.3f, 1.8f), Type = PadType.SMD, Shape = PadShape.Rect });
            fp.Pads.Add(new PcbPad { Number = "MP", At = new( 2.5f, 0f), Size = new(1.3f, 1.8f), Type = PadType.SMD, Shape = PadShape.Rect });
            OutlineRect(fp, 2.0f, 2.0f);
            return fp;
        }

        // ── TO-92
        private static PcbFootprint TO92()
        {
            var fp = new PcbFootprint { LibId = "Package_TO_SOT_THT:TO-92_Inline", Reference = "Q?", Value = "" };
            fp.Pads.Add(new PcbPad { Number = "1", At = new(-1.27f, 0), Size = new(1.6f, 1.6f), Drill = 0.8f, Type = PadType.Thru, Shape = PadShape.Round });
            fp.Pads.Add(new PcbPad { Number = "2", At = new(0,      0), Size = new(1.6f, 1.6f), Drill = 0.8f, Type = PadType.Thru, Shape = PadShape.Round });
            fp.Pads.Add(new PcbPad { Number = "3", At = new( 1.27f, 0), Size = new(1.6f, 1.6f), Drill = 0.8f, Type = PadType.Thru, Shape = PadShape.Round });
            fp.Graphics.Add(new PcbGraphicLine { Start = new(-2.2f, -1.3f), End = new(2.2f, -1.3f), Layer = PcbLayer.FSilkS, Width = 0.12f });
            fp.Graphics.Add(new PcbGraphicCircle { Center = new(0, -2.5f), Radius = 1.5f, Layer = PcbLayer.FSilkS, Width = 0.12f });
            return fp;
        }

        // ── TO-220
        private static PcbFootprint TO220()
        {
            var fp = new PcbFootprint { LibId = "Package_TO_SOT_THT:TO-220-3_Vertical", Reference = "Q?", Value = "" };
            for (int i = 0; i < 3; i++)
                fp.Pads.Add(new PcbPad { Number = $"{i+1}", At = new(-2.54f + i * 2.54f, 0),
                    Size = new(1.8f, 1.8f), Drill = 1.0f, Type = PadType.Thru, Shape = PadShape.Round });
            OutlineRect(fp, 3.5f, 2.5f);
            return fp;
        }

        // ── 헬퍼: 실크 외곽선
        private static void OutlineRect(PcbFootprint fp, float hw, float hh)
        {
            fp.Graphics.AddRange(new PcbItem[]
            {
                new PcbGraphicLine { Start = new(-hw, -hh), End = new(hw, -hh), Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new(hw, -hh),  End = new(hw,  hh), Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new(hw,  hh),  End = new(-hw,  hh),Layer = PcbLayer.FSilkS, Width = 0.12f },
                new PcbGraphicLine { Start = new(-hw,  hh), End = new(-hw, -hh),Layer = PcbLayer.FSilkS, Width = 0.12f },
            });
        }
    }
}
