using System.Collections.Generic;
using System.Drawing;

namespace KiCadDesigner.Schematic
{
    // ══════════════════════════════════════════════════════════════
    // 내장 심볼 라이브러리 (KiCad 스펙 기반)
    // LibId 형식: "Library:Name"  (예: "Device:R", "Power:GND")
    // 그래픽 단위: mm (KiCad 기본 그리드 1.27mm = 50mil)
    // ══════════════════════════════════════════════════════════════
    public static class SchSymbolLibrary
    {
        private static readonly Dictionary<string, SchSymbolDef> _defs = new();

        public static IReadOnlyDictionary<string, SchSymbolDef> All => _defs;

        static SchSymbolLibrary() { BuildLibrary(); }

        public static SchSymbolDef? Get(string libId, int unit = 1) =>
            _defs.GetValueOrDefault(Key(libId, unit));

        public static void Register(IEnumerable<SchSymbolDef> definitions)
        {
            foreach (var definition in definitions)
                Add(definition);
        }

        private static string Key(string id, int unit) => unit == 1 ? id : $"{id}\0{unit}";

        private static void Add(SchSymbolDef def) => _defs[Key(def.LibId, def.Unit)] = def;

        // ── 헬퍼: SchStroke 기본값
        private static SchStroke S(float w = 0.1f) => new(w);

        // ── 핀 생성
        private static SchPin Pin(string name, string num,
                                  float x, float y, float angle,
                                  float len = 2.54f,
                                  PinElecType et = PinElecType.Passive) =>
            new() { Name = name, Number = num,
                    At = new SchPoint(x, y), Angle = angle,
                    Length = len, ElecType = et };

        // ── Polyline (KiCad polyline 토큰)
        private static SymPolyline Poly(bool fill, float w, params float[] coords)
        {
            var pts = new List<SchPoint>();
            for (int i = 0; i + 1 < coords.Length; i += 2)
                pts.Add(new SchPoint(coords[i], coords[i + 1]));
            return new SymPolyline(pts, S(w), fill);
        }

        // ── Rectangle
        private static SymRectangle Rect(float x1, float y1, float x2, float y2, float w = 0.1f, bool fill = false) =>
            new(new SchPoint(x1, y1), new SchPoint(x2, y2), S(w), fill);

        // ── Circle
        private static SymCircle Circ(float cx, float cy, float r, float w = 0.1f, bool fill = false) =>
            new(new SchPoint(cx, cy), r, S(w), fill);

        // ── Text (SymText)
        private static SymText Txt(string text, float x, float y, float angle = 0f, float sz = 1.27f) =>
            new(text, new SchPoint(x, y), angle, new SchEffects(new SchFont(Size: sz)));

        private static void BuildLibrary()
        {
            // ════════════════════════════════════════════════════
            // Device:R  저항
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:R", Name = "R", Desc = "Resistor",
                    Keyword = "R res resistor" };
                // 핀: pin 1 왼쪽, pin 2 오른쪽
                // KiCad에서 Angle=0 → 핀이 왼쪽(west)에서 뻗음(핀 끝점이 at)
                d.Pins.Add(Pin("~", "1", -1.016f, 0f,   0f, 1.016f));
                d.Pins.Add(Pin("~", "2",  1.016f, 0f, 180f, 1.016f));
                // 직사각형 바디 (KiCad rectangle)
                d.Rects.Add(Rect(-1.016f, -0.635f, 1.016f, 0.635f, 0.1f, true));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:C  무극성 커패시터
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:C", Name = "C", Desc = "Unpolarized Capacitor",
                    Keyword = "C cap capacitor" };
                d.Pins.Add(Pin("~", "1", 0f, -1.524f,  90f, 0.508f));
                d.Pins.Add(Pin("~", "2", 0f,  1.524f, 270f, 0.508f));
                d.Polylines.Add(Poly(false, 0.3f, -2f, -0.5f,  2f, -0.5f));
                d.Polylines.Add(Poly(false, 0.3f, -2f,  0.5f,  2f,  0.5f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:C_Polarized  전해 커패시터
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:C_Polarized", Name = "C_Polarized",
                    Desc = "Polarized Capacitor", Keyword = "C cap capacitor electrolytic" };
                d.Pins.Add(Pin("+", "1", 0f, -1.524f,  90f, 0.508f, PinElecType.PowerIn));
                d.Pins.Add(Pin("~", "2", 0f,  1.524f, 270f, 0.508f));
                d.Polylines.Add(Poly(false, 0.3f, -2f, -0.5f,  2f, -0.5f));
                d.Polylines.Add(Poly(false, 0.1f, -2f,  0.5f,  2f,  0.5f));
                // + 기호
                d.Polylines.Add(Poly(false, 0.15f, -0.5f, -1.1f,  0.5f, -1.1f));
                d.Polylines.Add(Poly(false, 0.15f,  0f,   -0.6f,  0f,   -1.6f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:L  인덕터
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:L", Name = "L", Desc = "Inductor",
                    Keyword = "L inductor coil ferrite" };
                d.Pins.Add(Pin("~", "1", 0f, -2.54f,  90f));
                d.Pins.Add(Pin("~", "2", 0f,  2.54f, 270f));
                // 반원 3개 (polyline로 근사)
                d.Polylines.Add(Poly(false, 0.1f,
                     0f,-2.032f,  -0.508f,-1.524f, -0.508f,-1.016f,
                    -0.508f,-0.508f, 0f,0f));
                d.Polylines.Add(Poly(false, 0.1f,
                     0f,-1.016f,   0.508f,-0.508f,  0.508f,0f,
                     0.508f,0.508f, 0f,1.016f));
                d.Polylines.Add(Poly(false, 0.1f,
                     0f,0f,        -0.508f,0.508f, -0.508f,1.016f,
                    -0.508f,1.524f, 0f,2.032f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:D  다이오드
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:D", Name = "D", Desc = "Diode",
                    Keyword = "D diode rectifier" };
                d.Pins.Add(Pin("K", "2", -1.524f, 0f,   0f, 0.508f));
                d.Pins.Add(Pin("A", "1",  1.524f, 0f, 180f, 0.508f));
                // 삼각형 (polyline)
                d.Polylines.Add(Poly(true, 0.1f,
                    -0.762f,-1.016f,  -0.762f,1.016f, 0.762f,0f, -0.762f,-1.016f));
                // 카소드 선
                d.Polylines.Add(Poly(false, 0.1f, 0.762f,-1.016f, 0.762f,1.016f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:LED
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:LED", Name = "LED", Desc = "LED",
                    Keyword = "LED diode light" };
                d.Pins.Add(Pin("K", "2", -1.524f, 0f,   0f, 0.508f));
                d.Pins.Add(Pin("A", "1",  1.524f, 0f, 180f, 0.508f));
                d.Polylines.Add(Poly(true, 0.1f,
                    -0.762f,-1.016f, -0.762f,1.016f, 0.762f,0f, -0.762f,-1.016f));
                d.Polylines.Add(Poly(false, 0.1f, 0.762f,-1.016f, 0.762f,1.016f));
                // 발광 화살표 2개
                d.Polylines.Add(Poly(false, 0.1f, 0.762f,-0.508f, 1.524f,-1.27f));
                d.Polylines.Add(Poly(false, 0.1f, 1.524f,-1.27f,  1.016f,-1.27f));
                d.Polylines.Add(Poly(false, 0.1f, 1.524f,-1.27f,  1.524f,-0.762f));
                d.Polylines.Add(Poly(false, 0.1f, 0.254f,-0.508f, 1.016f,-1.27f));
                d.Polylines.Add(Poly(false, 0.1f, 1.016f,-1.27f,  0.508f,-1.27f));
                d.Polylines.Add(Poly(false, 0.1f, 1.016f,-1.27f,  1.016f,-0.762f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:Q_NPN_BCE  NPN BJT
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:Q_NPN_BCE", Name = "Q_NPN_BCE",
                    Desc = "NPN Bipolar Junction Transistor", Keyword = "NPN BJT transistor" };
                d.Pins.Add(Pin("B", "1", -2.54f,  0f,     0f, 1.016f, PinElecType.Input));
                d.Pins.Add(Pin("C", "2",  1.016f,-2.54f, 270f, 1.524f, PinElecType.Output));
                d.Pins.Add(Pin("E", "3",  1.016f, 2.54f,  90f, 1.524f, PinElecType.Output));
                d.Circles.Add(Circ(0.508f, 0f, 2.032f, 0.1f));
                // 세로선 (Base)
                d.Polylines.Add(Poly(false, 0.3f, 0.508f,-1.524f, 0.508f,1.524f));
                // 베이스 연결선
                d.Polylines.Add(Poly(false, 0.1f, -1.524f,0f,  0.508f,0f));
                // 컬렉터 사선
                d.Polylines.Add(Poly(false, 0.1f,  0.508f,-0.762f,  1.016f,-1.524f));
                // 이미터 사선 + 화살표
                d.Polylines.Add(Poly(false, 0.1f,  0.508f,0.762f,   1.016f,1.524f));
                d.Polylines.Add(Poly(false, 0.1f,  0.508f,1.016f,   1.016f,1.524f, 0.762f,1.016f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:Q_NMOS_GSD  N-ch MOSFET
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:Q_NMOS_GSD", Name = "Q_NMOS_GSD",
                    Desc = "N-ch MOSFET", Keyword = "MOSFET NMOS FET transistor" };
                d.Pins.Add(Pin("G", "1", -2.54f, 0f,     0f, 1.524f, PinElecType.Input));
                d.Pins.Add(Pin("S", "2",  1.016f, 2.54f,  90f, 1.016f, PinElecType.Output));
                d.Pins.Add(Pin("D", "3",  1.016f,-2.54f, 270f, 1.016f, PinElecType.Output));
                d.Circles.Add(Circ(0.508f, 0f, 2.032f, 0.1f));
                // 게이트 절연선 (두꺼운 세로선)
                d.Polylines.Add(Poly(false, 0.3f, -0.762f,-1.524f, -0.762f,1.524f));
                // 채널 세그먼트 3개 (D/S/B)
                d.Polylines.Add(Poly(false, 0.1f, -0.762f,-1.016f, 0.508f,-1.016f));
                d.Polylines.Add(Poly(false, 0.1f, -0.762f, 0f,     0.508f, 0f));
                d.Polylines.Add(Poly(false, 0.1f, -0.762f, 1.016f, 0.508f, 1.016f));
                // D/S 연결
                d.Polylines.Add(Poly(false, 0.1f, 0.508f,-1.016f, 0.508f,-1.524f));
                d.Polylines.Add(Poly(false, 0.1f, 0.508f, 1.016f, 0.508f, 1.524f));
                // Body 화살표
                d.Polylines.Add(Poly(false, 0.1f, 0.508f,0f, 1.016f,0f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:SW_Push  푸시 스위치
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:SW_Push", Name = "SW_Push",
                    Desc = "Push Switch", Keyword = "switch push button" };
                d.Pins.Add(Pin("1", "1", -2.032f, 0f,   0f));
                d.Pins.Add(Pin("2", "2",  2.032f, 0f, 180f));
                // 가동접점선
                d.Polylines.Add(Poly(false, 0.1f, -0.762f,0f, 0.762f,0.762f));
                // 접점 원
                d.Circles.Add(Circ(-0.762f, 0f, 0.254f, 0.1f, true));
                d.Circles.Add(Circ( 0.762f, 0f, 0.254f, 0.1f, true));
                // 버튼 선
                d.Polylines.Add(Poly(false, 0.2f, 0f,0.762f,  0f,1.524f));
                d.Polylines.Add(Poly(false, 0.2f, -0.508f,1.524f, 0.508f,1.524f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Device:Crystal  수정 발진자
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Device:Crystal", Name = "Crystal",
                    Desc = "Crystal Oscillator", Keyword = "crystal xtal oscillator resonator" };
                d.Pins.Add(Pin("1", "1", 0f, -2.54f,  90f));
                d.Pins.Add(Pin("2", "2", 0f,  2.54f, 270f));
                d.Rects.Add(Rect(-0.762f,-0.762f, 0.762f,0.762f, 0.2f, false));
                d.Polylines.Add(Poly(false, 0.1f, 0f,-1.524f, 0f,-0.762f));
                d.Polylines.Add(Poly(false, 0.1f, 0f, 1.524f, 0f, 0.762f));
                d.Polylines.Add(Poly(false, 0.2f, -1.524f,-0.762f, -1.524f,0.762f));
                d.Polylines.Add(Poly(false, 0.2f,  1.524f,-0.762f,  1.524f,0.762f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Connector:Conn_01x02  2핀 커넥터
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Connector:Conn_01x02", Name = "Conn_01x02",
                    Desc = "Generic Connector 1×2", Keyword = "connector 2pin" };
                d.Pins.Add(Pin("Pin_1", "1", -2.54f, -1.27f, 0f));
                d.Pins.Add(Pin("Pin_2", "2", -2.54f,  1.27f, 0f));
                d.Rects.Add(Rect(-1.016f,-2.032f, 1.016f,2.032f, 0.1f, false));
                d.Circles.Add(Circ(-0.508f,-1.27f, 0.381f, 0.1f));
                d.Circles.Add(Circ(-0.508f, 1.27f, 0.381f, 0.1f));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Connector:Conn_01x04  4핀 커넥터
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "Connector:Conn_01x04", Name = "Conn_01x04",
                    Desc = "Generic Connector 1×4", Keyword = "connector 4pin" };
                for (int i = 0; i < 4; i++)
                {
                    float y = -3.81f + i * 2.54f;
                    d.Pins.Add(Pin($"Pin_{i+1}", $"{i+1}", -2.54f, y, 0f));
                    d.Circles.Add(Circ(-0.508f, y, 0.381f, 0.1f));
                }
                d.Rects.Add(Rect(-1.016f,-4.572f, 1.016f,4.572f, 0.1f, false));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // MCU:STM32F103C8Tx
            // ════════════════════════════════════════════════════
            {
                var d = new SchSymbolDef { LibId = "MCU:STM32F103C8Tx", Name = "STM32F103C8Tx",
                    Desc = "STM32F103 Cortex-M3 48-pin", Keyword = "STM32 ARM Cortex-M3" };
                string[] leftPins  = { "VBAT","PC13","PC14","PC15","OSC_IN","OSC_OUT",
                                       "NRST","VDDA","PA0","PA1","PA2","PA3",
                                       "PA4","PA5","PA6","PA7" };
                string[] rightPins = { "PB0","PB1","PB10","PB11","VSS","VDD",
                                       "BOOT0","PB8","PB9","PA8","PA9","PA10",
                                       "PA11","PA12","PA13","PA14" };
                for (int i = 0; i < leftPins.Length; i++)
                    d.Pins.Add(Pin(leftPins[i],  $"{i+1}",
                                  -10.16f, -19.05f + i * 2.54f, 0f, 1.016f));
                for (int i = 0; i < rightPins.Length; i++)
                    d.Pins.Add(Pin(rightPins[i], $"{i + leftPins.Length + 1}",
                                   10.16f, -19.05f + i * 2.54f, 180f, 1.016f));
                d.Rects.Add(Rect(-9.144f,-20.066f, 9.144f,20.066f, 0.1f, false));
                Add(d);
            }

            // ════════════════════════════════════════════════════
            // Power symbols (VCC / GND 계열)
            // ════════════════════════════════════════════════════
            AddPowerRail("Power:VCC",  "VCC");
            AddPowerRail("Power:VDD",  "VDD");
            AddPowerRail("Power:+3V3", "+3V3");
            AddPowerRail("Power:+5V",  "+5V");
            AddGnd("Power:GND",      "GND");
            AddGnd("Power:GNDA",     "GNDA");
            AddGnd("Power:PWR_FLAG", "PWR_FLAG");
        }

        private static void AddPowerRail(string libId, string name)
        {
            var d = new SchSymbolDef { LibId = libId, Name = name, Desc = $"Power Supply {name}",
                Keyword = "power supply rail" };
            d.Pins.Add(Pin("~", "1", 0f, 0f, 270f, 0f, PinElecType.PowerIn));
            // 세로선 + 수평선
            d.Polylines.Add(Poly(false, 0.2f, 0f,0f,  0f,-1.016f));
            d.Polylines.Add(Poly(false, 0.2f, -0.762f,-1.016f, 0.762f,-1.016f));
            d.Texts.Add(Txt(name, 0f, -1.524f));
            Add(d);
        }

        private static void AddGnd(string libId, string name)
        {
            var d = new SchSymbolDef { LibId = libId, Name = name, Desc = $"Ground {name}",
                Keyword = "power ground GND" };
            d.Pins.Add(Pin("~", "1", 0f, 0f, 90f, 0f, PinElecType.PowerIn));
            // GND 사다리꼴 기호
            d.Polylines.Add(Poly(false, 0.2f, 0f,0f, 0f,1.016f));
            d.Polylines.Add(Poly(false, 0.2f, -1.016f,1.016f, 1.016f,1.016f));
            d.Polylines.Add(Poly(false, 0.2f, -0.508f,1.524f, 0.508f,1.524f));
            d.Polylines.Add(Poly(false, 0.2f, -0.127f,2.032f, 0.127f,2.032f));
            Add(d);
        }

        // ── 카테고리 목록
        public static List<string> GetCategories()
        {
            var cats = new HashSet<string>();
            foreach (var k in _defs.Keys)
            {
                int idx = k.IndexOf(':');
                if (idx >= 0) cats.Add(k[..idx]);
            }
            var list = new List<string>(cats);
            list.Sort();
            return list;
        }

        public static List<SchSymbolDef> GetByCategory(string cat)
        {
            var list = new List<SchSymbolDef>();
            foreach (var (k, v) in _defs)
                if (k.StartsWith(cat + ":")) list.Add(v);
            list.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName));
            return list;
        }

        public static List<SchSymbolDef> SearchAll(string query)
        {
            var lower = query.ToLowerInvariant();
            var list  = new List<SchSymbolDef>();
            foreach (var (k, v) in _defs)
                if (v.LibId.Contains(lower, StringComparison.OrdinalIgnoreCase) ||
                    v.Name.ToLower().Contains(lower) ||
                    v.Desc.ToLower().Contains(lower) ||
                    v.Keyword.ToLower().Contains(lower))
                    list.Add(v);
            list.Sort((a, b) => string.Compare(a.LibId, b.LibId));
            return list;
        }
    }
}
