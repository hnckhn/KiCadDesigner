using System.Globalization;
using System.Text.RegularExpressions;

namespace KiCadDesigner.PCB;

internal sealed record GerberAperture(char Shape, float Width, float Height, float Hole, int Vertices = 0, float Rotation = 0, PointF[]? Corners = null, float Radius = 0);
internal sealed record GerberMark(PointF[][] Paths, GerberAperture? Aperture, bool Dark, bool Flash)
{
    internal RectangleF Bounds { get; } = GetBounds(Paths, Aperture);

    private static RectangleF GetBounds(PointF[][] paths, GerberAperture? aperture)
    {
        float left = float.PositiveInfinity, right = float.NegativeInfinity, low = float.PositiveInfinity, high = float.NegativeInfinity;
        foreach (var contour in paths)
            foreach (var point in contour)
            {
                left = Math.Min(left, point.X);
                right = Math.Max(right, point.X);
                low = Math.Min(low, point.Y);
                high = Math.Max(high, point.Y);
            }
        float dx = (aperture?.Width ?? 0) / 2, dy = (aperture?.Height ?? 0) / 2;
        return RectangleF.FromLTRB(left - dx, low - dy, right + dx, high + dy);
    }
}
internal sealed record GerberLayer(string Name, IReadOnlyList<GerberMark> Marks, RectangleF Bounds, IReadOnlyList<string> Warnings)
{
    internal static GerberLayer Read(string path)
    {
        var content = File.ReadAllText(path);
        var reader = new GerberReader();
        if (Path.GetExtension(path).Equals(".drl", StringComparison.OrdinalIgnoreCase) ||
            content.TrimStart().StartsWith("M48", StringComparison.OrdinalIgnoreCase))
            reader.ReadDrill(content);
        else reader.ReadArtwork(content);
        var bounds = reader.Marks.Select(mark => mark.Bounds).ToArray();
        return new(Path.GetFileName(path), reader.Marks,
            bounds.Length == 0 ? RectangleF.Empty : bounds.Aggregate(RectangleF.Union), reader.Warnings.ToArray());
    }
}

internal sealed partial class GerberReader
{
    internal List<GerberMark> Marks { get; } = [];
    internal HashSet<string> Warnings { get; } = [];
    private readonly Dictionary<int, GerberAperture> _apertures = [];
    private readonly List<List<PointF>> _contours = [];
    private PointF _position;
    private GerberAperture? _aperture;
    private bool _kiCadRoundRect;
    private float _unit = 1;
    private int _xWhole = 2, _xDigits = 4, _yWhole = 2, _yDigits = 4;
    private int _operation = 2, _interpolation = 1;
    private bool _trailing, _incremental, _region, _dark = true, _singleQuadrant;

    [GeneratedRegex(@"%[^%]*%|[^%]+", RegexOptions.Singleline)] private static partial Regex Blocks();
    [GeneratedRegex(@"([A-Z])([+-]?(?:\d+(?:\.\d*)?|\.\d+))")] private static partial Regex Words();
    [GeneratedRegex(@"^ADD(\d+)([^,]+)(?:,(.*))?$")] private static partial Regex Aperture();
    [GeneratedRegex(@"^FS([LT])([AI])X(\d)(\d)Y(\d)(\d)")] private static partial Regex Format();
    [GeneratedRegex(@"^T(\d+)C([\d.]+)")] private static partial Regex DrillTool();
    [GeneratedRegex(@"(?:FILE_FORMAT\s*=\s*(\d):(\d)|,(0+)\.(0+))", RegexOptions.IgnoreCase)] private static partial Regex DrillFormat();

    internal void ReadArtwork(string input)
    {
        foreach (Match block in Blocks().Matches(input))
        {
            var token = block.Value.Trim();
            bool extended = token.StartsWith('%');
            token = token.Trim('%');
            if (extended && token.StartsWith("AM", StringComparison.Ordinal))
            {
                if (token.StartsWith("AMRoundRect*", StringComparison.Ordinal) &&
                    token.Contains("4,1,4,$2,$3,$4,$5,$6,$7,$8,$9,$2,$3,0", StringComparison.Ordinal))
                    _kiCadRoundRect = true;
                continue;
            }
            foreach (var statement in token.Split('*', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var code = statement.Replace("\r", "").Replace("\n", "");
                if (extended) Parameter(code);
                else Draw(code);
            }
        }
        if (_region) FinishRegion();
    }

    private void Parameter(string code)
    {
        if (Format().Match(code) is { Success: true } format)
        {
            _trailing = format.Groups[1].Value == "T";
            _incremental = format.Groups[2].Value == "I";
            _xWhole = Digits(format, 3); _xDigits = Digits(format, 4);
            _yWhole = Digits(format, 5); _yDigits = Digits(format, 6);
        }
        else if (code == "MOIN") _unit = 25.4f;
        else if (code == "MOMM") _unit = 1;
        else if (code is "LPD" or "LPC") _dark = code == "LPD";
        else if (Aperture().Match(code) is { Success: true } aperture)
        {
            int id = Digits(aperture, 1);
            string type = aperture.Groups[2].Value;
            var values = aperture.Groups[3].Value.Split('X').Select(value => Number(value)).ToArray();
            float A(int index) => index < values.Length ? values[index] : 0;
            float w = A(0) * _unit;
            if (type is "C" or "R" or "O" or "P" && w > 0)
                _apertures[id] = new(type[0], w, (type is "R" or "O" ? A(1) * _unit : w),
                    A(type switch { "C" => 1, "P" => 3, _ => 2 }) * _unit, type == "P" ? (int)A(1) : 0,
                    type == "P" ? A(2) : 0);
            else if (type == "RoundRect" && _kiCadRoundRect && values.Length >= 9 && w > 0)
            {
                var corners = Enumerable.Range(0, 4)
                    .Select(n => new PointF(A(2 * n + 1) * _unit, A(2 * n + 2) * _unit)).ToArray();
                _apertures[id] = new('K', 2 * (corners.Max(point => Math.Abs(point.X)) + w),
                    2 * (corners.Max(point => Math.Abs(point.Y)) + w), 0, Corners: corners, Radius: w);
            }
            else Warnings.Add($"지원하지 않는 조리개 D{id} ({type})");
        }
        else if (code.StartsWith("SR", StringComparison.Ordinal) && code.Length > 2 ||
                 code.StartsWith("AB", StringComparison.Ordinal) ||
                 code.StartsWith("LM", StringComparison.Ordinal) && code != "LMN" ||
                 code.StartsWith("LR", StringComparison.Ordinal) && code != "LR0" ||
                 code.StartsWith("LS", StringComparison.Ordinal) && code != "LS1")
            Warnings.Add($"지원하지 않는 Gerber 변환 ({code})");
    }

    private void Draw(string code)
    {
        if (code.StartsWith("G04", StringComparison.Ordinal) || code.StartsWith("M", StringComparison.Ordinal)) return;
        var fields = Words().Matches(code);
        string? x = null, y = null, i = null, j = null;
        foreach (Match field in fields)
        {
            var value = field.Groups[2].Value;
            switch (field.Groups[1].Value)
            {
                case "G":
                    switch ((int)Number(value))
                    {
                        case 1: _interpolation = 1; break;
                        case 2: _interpolation = 2; break;
                        case 3: _interpolation = 3; break;
                        case 36: _region = true; _contours.Clear(); break;
                        case 37: FinishRegion(); break;
                        case 74: _singleQuadrant = true; break;
                        case 75: _singleQuadrant = false; break;
                    }
                    break;
                case "D":
                    int command = (int)Number(value);
                    if (command >= 10) _aperture = _apertures.GetValueOrDefault(command);
                    else if (command is >= 1 and <= 3) _operation = command;
                    break;
                case "X": x = value; break;
                case "Y": y = value; break;
                case "I": i = value; break;
                case "J": j = value; break;
            }
        }
        if (x == null && y == null && i == null && j == null) return;
        float Axis(string? value, float previous, int whole, int fraction) =>
            value == null ? previous : (_incremental ? previous : 0) + Coordinate(value, whole, fraction);
        var next = new PointF(Axis(x, _position.X, _xWhole, _xDigits), Axis(y, _position.Y, _yWhole, _yDigits));
        if (_operation == 1)
        {
            var points = _interpolation == 1 ? new[] { _position, next } : Arc(next,
                i == null ? 0 : Coordinate(i, _xWhole, _xDigits), j == null ? 0 : Coordinate(j, _yWhole, _yDigits));
            if (_region)
            {
                if (_contours.Count == 0) _contours.Add([_position]);
                _contours[^1].AddRange(points.Skip(1));
            }
            else if (_aperture?.Shape == 'C') Marks.Add(new([points], _aperture, _dark, false));
            else if (_aperture != null) Warnings.Add("원형 이외 조리개를 사용한 선은 표시하지 않습니다.");
        }
        else if (_operation == 2 && _region) _contours.Add([next]);
        else if (_operation == 3 && _aperture != null) Marks.Add(new([[next]], _aperture, _dark, true));
        _position = next;
    }

    private void FinishRegion()
    {
        var paths = _contours.Where(path => path.Count >= 3).Select(path => path.ToArray()).ToArray();
        if (paths.Length != 0) Marks.Add(new(paths, null, _dark, false));
        _contours.Clear();
        _region = false;
    }

    private PointF[] Arc(PointF next, float i, float j)
    {
        var center = new PointF(_position.X + i, _position.Y + j);
        float Angle(PointF point, PointF c) => MathF.Atan2(point.Y - c.Y, point.X - c.X);
        float Radius(PointF point, PointF c) => MathF.Sqrt(MathF.Pow(point.X - c.X, 2) + MathF.Pow(point.Y - c.Y, 2));
        float Sweep(PointF c)
        {
            float a = Angle(_position, c), b = Angle(next, c);
            float delta = (b - a + MathF.Tau) % MathF.Tau;
            return _interpolation == 2 ? delta - MathF.Tau : delta == 0 ? MathF.Tau : delta;
        }
        if (_singleQuadrant)
        {
            var candidates = from x in new[] { i, -i } from y in new[] { j, -j }
                let candidate = new PointF(_position.X + x, _position.Y + y)
                let sweep = Math.Abs(Sweep(candidate))
                where sweep <= MathF.PI / 2 + .003f
                orderby Math.Abs(Radius(_position, candidate) - Radius(next, candidate))
                select candidate;
            center = candidates.DefaultIfEmpty(center).First();
        }
        float radius = Radius(_position, center), start = Angle(_position, center), span = Sweep(center);
        if (radius < .0001f) return [_position, next];
        int count = Math.Clamp((int)Math.Ceiling(Math.Abs(span) * Math.Max(12, MathF.Sqrt(radius * 50))), 4, 360);
        var points = new PointF[count + 1];
        points[0] = _position;
        for (int k = 1; k < count; k++)
        {
            float angle = start + span * k / count;
            points[k] = new(center.X + radius * MathF.Cos(angle), center.Y + radius * MathF.Sin(angle));
        }
        points[^1] = next;
        return points;
    }

    internal void ReadDrill(string input)
    {
        bool hasFormat = false;
        foreach (var line in input.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.TrimEntries))
        {
            if (line.StartsWith("INCH", StringComparison.OrdinalIgnoreCase) || line.StartsWith("METRIC", StringComparison.OrdinalIgnoreCase))
            {
                bool inch = line.StartsWith("INCH", StringComparison.OrdinalIgnoreCase);
                _unit = inch ? 25.4f : 1;
                _trailing = line.Contains(",TZ", StringComparison.OrdinalIgnoreCase);
                if (!hasFormat) { _xWhole = _yWhole = inch ? 2 : 3; _xDigits = _yDigits = inch ? 4 : 3; }
            }
            if (DrillFormat().Match(line) is { Success: true } format)
            {
                _xWhole = _yWhole = format.Groups[1].Success ? Digits(format, 1) : format.Groups[3].Length;
                _xDigits = _yDigits = format.Groups[2].Success ? Digits(format, 2) : format.Groups[4].Length;
                hasFormat = true;
            }
            if (line.StartsWith(';') || line.Length == 0) continue;
            if (DrillTool().Match(line) is { Success: true } definition)
            {
                float diameter = Number(definition.Groups[2].Value) * _unit;
                _apertures[Digits(definition, 1)] = new('C', diameter, diameter, 0);
                continue;
            }
            if (line[0] == 'T') { _aperture = _apertures.GetValueOrDefault((int)Number(line[1..])); continue; }
            if ((line.StartsWith("G00", StringComparison.Ordinal) || line.StartsWith("G01", StringComparison.Ordinal) ||
                 line.StartsWith("G02", StringComparison.Ordinal) || line.StartsWith("G03", StringComparison.Ordinal)) &&
                (line.Contains('X') || line.Contains('Y')))
                Warnings.Add("Excellon 라우팅 명령은 표시하지 않습니다.");
            if (line[0] is not ('X' or 'Y') || _aperture == null) continue;
            var locations = Words().Matches(line).Where(field => field.Groups[1].Value is "X" or "Y").ToArray();
            if (!hasFormat && locations.Any(field => !field.Groups[2].Value.Contains('.')))
                Warnings.Add("Excellon 좌표 자릿수가 없어 기본 형식을 적용했습니다.");
            if (line.Contains("G85", StringComparison.Ordinal))
            {
                int separator = line.IndexOf("G85", StringComparison.Ordinal);
                var start = ReadPoint(locations.Where(field => field.Index < separator), _position);
                var end = ReadPoint(locations.Where(field => field.Index > separator), start);
                Marks.Add(new([[start, end]], _aperture, true, false));
                _position = end;
            }
            else
            {
                _position = ReadPoint(locations, _position);
                Marks.Add(new([[_position]], _aperture, true, true));
            }
        }

        PointF ReadPoint(IEnumerable<Match> fields, PointF previous)
        {
            foreach (var field in fields)
                if (field.Groups[1].Value == "X") previous.X = Coordinate(field.Groups[2].Value, _xWhole, _xDigits);
                else previous.Y = Coordinate(field.Groups[2].Value, _yWhole, _yDigits);
            return previous;
        }
    }

    private float Coordinate(string raw, int whole, int fractional)
    {
        if (raw.Contains('.')) return Number(raw) * _unit;
        bool negative = raw.StartsWith('-');
        var digits = raw.TrimStart('+', '-');
        if (_trailing) digits = digits.PadRight(whole + fractional, '0');
        return (negative ? -1 : 1) * Number(digits) / MathF.Pow(10, fractional) * _unit;
    }

    private static int Digits(Match match, int index) => (int)Number(match.Groups[index].Value);
    private static float Number(string value) =>
        float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float result) && float.IsFinite(result) ? result : 0;
}
