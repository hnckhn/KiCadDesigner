using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using KiCadDesigner.PCB;
using KiCadDesigner.Schematic;

namespace KiCadDesigner.Controls;

// Keep one current snapshot and retain only changed owners in each history entry.
internal sealed class DocumentHistory
{
    private static readonly ConditionalWeakTable<object, DocumentHistory> Histories = new();
    private static readonly Dictionary<Type, PropertyInfo[]> Properties = new();
    private const int Limit = 24;
    private readonly object _document;
    private readonly List<Change[]> _undo = new();
    private readonly Stack<Change[]> _redo = new();
    private Dictionary<object, object?[]> _current;

    private sealed record Change(object Owner, object?[]? Before, object?[]? After);

    private DocumentHistory(object document)
    {
        _document = document;
        _current = Capture(null);
    }

    public static DocumentHistory For(object document) => Histories.GetValue(document, item => new(item));
    internal bool CanUndo => _undo.Count > 0;
    internal bool CanRedo => _redo.Count > 0;

    public bool Record()
    {
        var next = Capture(_current);
        var changes = new List<Change>();
        foreach (var (owner, state) in next)
        {
            _current.TryGetValue(owner, out var before);
            if (!ReferenceEquals(before, state)) changes.Add(new(owner, before, state));
        }
        foreach (var (owner, before) in _current)
            if (!next.ContainsKey(owner)) changes.Add(new(owner, before, null));
        if (changes.Count == 0) return false;
        _undo.Add(changes.ToArray());
        if (_undo.Count > Limit) _undo.RemoveAt(0);
        _redo.Clear();
        _current = next;
        return true;
    }

    public bool Restore(bool undo)
    {
        if (undo && _undo.Count == 0 || !undo && _redo.Count == 0) return false;
        var changes = undo ? _undo[^1] : _redo.Peek();
        foreach (var change in changes)
        {
            var target = undo ? change.Before : change.After;
            var source = undo ? change.After : change.Before;
            if (target == null) _current.Remove(change.Owner);
            else
            {
                RestoreOwner(change.Owner, target, source);
                _current[change.Owner] = target;
            }
        }
        if (undo)
        {
            _undo.RemoveAt(_undo.Count - 1);
            _redo.Push(changes);
        }
        else
        {
            _redo.Pop();
            _undo.Add(changes);
        }
        return true;
    }

    private Dictionary<object, object?[]> Capture(Dictionary<object, object?[]>? previous)
    {
        var result = new Dictionary<object, object?[]>(previous?.Count ?? 0, ReferenceEqualityComparer.Instance);
        Visit(_document);
        return result;

        void Visit(object? owner)
        {
            if (owner is not (SchSheet or SchItem or SchField or PcbBoard or PcbItem or IDictionary or IList) ||
                owner is Array || result.ContainsKey(owner)) return;
            object?[]? before = null;
            previous?.TryGetValue(owner, out before);

            if (owner is IDictionary dictionary)
            {
                var entries = new object?[dictionary.Count * 2];
                int index = 0;
                foreach (DictionaryEntry entry in dictionary)
                {
                    entries[index++] = entry.Key;
                    entries[index++] = entry.Value;
                }
                result.Add(owner, before != null && SameValue(before, entries) ? before : entries);
                foreach (var entry in entries) Visit(entry);
                return;
            }
            if (owner is IList list)
            {
                var items = before?.Length == list.Count ? before : null;
                if (items != null)
                    for (int i = 0; i < list.Count; i++)
                        if (!SameValue(items[i], list[i])) { items = null; break; }
                items ??= list.Cast<object?>().ToArray();
                result.Add(owner, items);
                foreach (var item in items) Visit(item);
                return;
            }

            var properties = TrackedProperties(owner.GetType());
            object?[]? changed = before == null ? new object?[properties.Length] : null;
            result.Add(owner, before ?? changed!);
            for (int i = 0; i < properties.Length; i++)
            {
                var property = properties[i];
                var value = property.GetValue(owner);
                if (property.SetMethod != null && (before == null || !SameValue(before[i], value)))
                {
                    changed ??= (object?[])before!.Clone();
                    changed[i] = value is Array array ? array.Clone() : value;
                }
                Visit(value);
            }
            if (changed != null) result[owner] = changed;
        }
    }

    private static PropertyInfo[] TrackedProperties(Type type)
    {
        if (!Properties.TryGetValue(type, out var properties))
        {
            properties = type.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(p => p.GetIndexParameters().Length == 0 && p.Name != "Selected" &&
                    (p.SetMethod != null || typeof(IList).IsAssignableFrom(p.PropertyType) ||
                     typeof(IDictionary).IsAssignableFrom(p.PropertyType))).ToArray();
            Properties.Add(type, properties);
        }
        return properties;
    }

    private static bool SameValue(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is object?[] a && right is object?[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (!SameValue(a[i], b[i])) return false;
            return true;
        }
        if (left is Array x && right is Array y)
        {
            if (x.Length != y.Length) return false;
            for (int i = 0; i < x.Length; i++)
                if (!SameValue(x.GetValue(i), y.GetValue(i))) return false;
            return true;
        }
        return left is not SchField && right is not SchField && Equals(left, right);
    }

    private static void RestoreOwner(object owner, object?[] target, object?[]? source)
    {
        if (owner is IDictionary dictionary)
        {
            dictionary.Clear();
            for (int i = 0; i < target.Length; i += 2) dictionary.Add(target[i]!, target[i + 1]);
            return;
        }
        if (owner is IList list)
        {
            int overlap = Math.Min(list.Count, target.Length);
            for (int i = 0; i < overlap; i++)
                if (!SameValue(list[i], target[i])) list[i] = target[i];
            while (list.Count > target.Length) list.RemoveAt(list.Count - 1);
            for (int i = overlap; i < target.Length; i++) list.Add(target[i]);
            return;
        }
        var properties = TrackedProperties(owner.GetType());
        for (int i = 0; i < properties.Length; i++)
        {
            var property = properties[i];
            if (property.SetMethod == null || source != null && SameValue(source[i], target[i])) continue;
            if (owner is SchComponent component && property.Name == "At")
                component.RestorePosition((SchPoint)target[i]!);
            else
                property.SetValue(owner, target[i] is Array array ? array.Clone() : target[i]);
        }
    }
}
