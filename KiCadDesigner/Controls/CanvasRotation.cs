using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

internal static class CanvasRotation
{
    public static float Angle(float angle) => ((angle + 90) % 360 + 360) % 360;

    public static SchPoint Turn(SchPoint point, SchPoint pivot) =>
        new(pivot.X + point.Y - pivot.Y, pivot.Y - point.X + pivot.X);

    public static PcbPoint Turn(PcbPoint point, PcbPoint pivot) =>
        new(pivot.X + point.Y - pivot.Y, pivot.Y - point.X + pivot.X);

    public static void Rotate(SchItem item, SchPoint pivot)
    {
        switch (item)
        {
            case SchComponent component:
                var fields = component.Fields.Values.Select(field => (Field: field, At: field.At)).ToArray();
                component.At = Turn(component.At, pivot);
                // Mirroring across one axis reverses handedness of the local rotation.
                component.Angle = Angle(component.Angle + (component.MirrorX ^ component.MirrorY ? 180 : 0));
                foreach (var (field, at) in fields)
                {
                    if (at.HasValue) field.At = Turn(at.Value, pivot);
                    field.Angle = Angle(field.Angle);
                }
                break;
            case SchWire wire:
                wire.Start = Turn(wire.Start, pivot); wire.End = Turn(wire.End, pivot);
                break;
            case SchLabel label:
                label.At = Turn(label.At, pivot); label.Angle = Angle(label.Angle);
                foreach (var field in label.Fields.Values)
                {
                    if (field.At is { } at) field.At = Turn(at, pivot);
                    field.Angle = Angle(field.Angle);
                }
                break;
            case SchDrawing drawing:
                drawing.Points = drawing.Points.Select(point => Turn(point, pivot)).ToArray();
                drawing.Angle = Angle(drawing.Angle);
                break;
            case SchJunction junction: junction.At = Turn(junction.At, pivot); break;
            case SchNoConnect mark: mark.At = Turn(mark.At, pivot); break;
        }
    }

    public static void Rotate(PcbItem item, PcbPoint pivot)
    {
        switch (item)
        {
            case PcbFootprint footprint:
                footprint.MoveTo(Turn(footprint.At, pivot));
                foreach (var text in footprint.Texts) text.Angle = Angle(text.Angle);
                footprint.Angle = Angle(footprint.Angle);
                foreach (var pad in footprint.Pads) pad.Angle = Angle(pad.Angle);
                break;
            case PcbTrack track:
                track.Start = Turn(track.Start, pivot); track.End = Turn(track.End, pivot);
                if (track.Mid is { } mid) track.Mid = Turn(mid, pivot);
                if (track.ArcVertices != null) track.ArcVertices = track.ArcVertices.Select(point => Turn(point, pivot)).ToArray();
                break;
            case PcbGraphicLine line: line.Start = Turn(line.Start, pivot); line.End = Turn(line.End, pivot); break;
            case PcbGraphicCircle circle: circle.Center = Turn(circle.Center, pivot); break;
            case PcbGraphicPath path:
                path.Vertices = path.Vertices.Select(point => Turn(point, pivot)).ToArray();
                path.Definition = PcbFileIo.RotateGraphicPath(path.Definition, point => Turn(point, pivot));
                break;
            case PcbVia via: via.At = Turn(via.At, pivot); break;
            case PcbText text: text.At = Turn(text.At, pivot); text.Angle = Angle(text.Angle); break;
            case PcbZone zone:
                zone.Polygon = zone.Polygon.Select(point => Turn(point, pivot)).ToList();
                for (int index = 0; index < zone.Fills.Count; index++)
                    zone.Fills[index] = zone.Fills[index] with { Points = zone.Fills[index].Points.Select(point => Turn(point, pivot)).ToArray() };
                break;
        }
    }
}
