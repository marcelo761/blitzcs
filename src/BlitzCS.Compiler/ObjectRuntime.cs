namespace BlitzCS.Compiler;

// Position records preserve observable legacy ordering without owning deleted
// objects. Only a live record's Value is strong; aliases own deleted identities.
internal static class ObjectRuntime
{
    internal const string Source = """
// Public so BB.Types classes can appear in public C# signatures; every member stays internal.
public abstract class __BlitzObject
{
    // Bounded reuse for repeated labels such as "[" + entry\label + "]".
    // Only immutable strings are held, never BASIC objects or their handles.
    [global::System.ThreadStatic]
    private static (string Prefix, string Value, string Suffix, string Tail, string Result)[] labels;

    internal static string FormatField(string prefix, string value, string suffix, string tail)
    {
        if ((long)prefix.Length + value.Length + suffix.Length + tail.Length > 256)
            return string.Concat(prefix, value, suffix, tail);
        var entries = labels ??= new (string, string, string, string, string)[512];
        int start = global::System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(value);
        for (int probe = 0; ; probe++)
        {
            ref var entry = ref entries[(start + probe) & (entries.Length - 1)];
            if (object.ReferenceEquals(entry.Value, value) && object.ReferenceEquals(entry.Prefix, prefix)
                && object.ReferenceEquals(entry.Suffix, suffix) && object.ReferenceEquals(entry.Tail, tail))
                return entry.Result;
            if (entry.Value is not null && probe < 3) continue;
            string result = string.Concat(prefix, value, suffix, tail);
            entry = (prefix, value, suffix, tail, result);
            return result;
        }
    }

    internal bool Alive = true;
    internal int HandleId;
    internal __BlitzObjectNode Position;
    internal abstract void ClearFields();
    internal virtual byte[] __PackFields() => System.Array.Empty<byte>();
    internal virtual void __UnpackFields(byte[] bytes) { }
    private static int __nextMarshalId;
    private static readonly object __marshalGate = new();
    internal static int Marshal(__BlitzObject value, string location)
    {
        if (value is null) return 0;
        Require(value, location);
        System.Collections.Concurrent.ConcurrentDictionary<int, (byte[] Bytes, System.Action<byte[]> WriteBack)> table;
        lock (__marshalGate)
        {
            if (System.AppContext.GetData("__BlitzCS.ObjectBuffers") is not System.Collections.Concurrent.ConcurrentDictionary<int, (byte[] Bytes, System.Action<byte[]> WriteBack)> existing)
            {
                existing = new();
                System.AppContext.SetData("__BlitzCS.ObjectBuffers", existing);
            }
            table = existing;
        }
        var id = System.Threading.Interlocked.Decrement(ref __nextMarshalId);
        if (id >= 0) id = -1;
        table[id] = (value.__PackFields(), value.__UnpackFields);
        return id;
    }
    internal static T RequireReference<T>(T value, string location) where T : __BlitzObject
    {
        if (value is null) throw new System.InvalidOperationException(location + ": Object does not exist.");
        return value;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static T Require<T>(T value, string location) where T : __BlitzObject
    {
        if (value is null || !value.Alive) throw Missing(location);
        return value;
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static System.InvalidOperationException Missing(string location) => new System.InvalidOperationException(location + ": Object does not exist.");
    internal static bool Equal(__BlitzObject left, __BlitzObject right) =>
        System.Object.ReferenceEquals(left is { Alive: true } ? left : null, right is { Alive: true } ? right : null);
}
// Field images lent to external struct-pointer parameters. Lend reserves an image while
// arguments are evaluated; Seal refreshes the call's images from live fields after the last
// argument; Return copies images back in reverse order after the call.
internal static class __BlitzFieldImage
{
    [System.ThreadStatic] private static System.Collections.Generic.Stack<(__BlitzObject Owner, byte[] Bytes, int Direction, string Location)> __lent;
    internal static System.Span<byte> Lend(__BlitzObject value, int direction, string location)
    {
        var lent = __lent ??= new();
        if (value is null)
        {
            lent.Push((null, null, 0, location));
            return default;
        }
        var bytes = __BlitzObject.Require(value, location).__PackFields();
        lent.Push((value, bytes, direction, location));
        return bytes;
    }
    internal static T Seal<T>(T value, int count) { Seal(count); return value; }
    internal static System.Span<byte> Seal(System.Span<byte> value, int count) { Seal(count); return value; }
    private static void Seal(int count)
    {
        foreach (var (owner, bytes, direction, location) in System.Linq.Enumerable.Take(__lent, count))
        {
            if (owner is null) continue;
            if (direction == 1) System.Array.Clear(bytes);
            else __BlitzObject.Require(owner, location).__PackFields().CopyTo(bytes, 0);
        }
    }
    internal static T Return<T>(T result, int count) { Return(count); return result; }
    internal static void Return(int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (owner, bytes, direction, location) = __lent.Pop();
            if (owner is null || direction == 0) continue;
            if (!owner.Alive) throw new System.InvalidOperationException(location + ": Object was deleted during the external call.");
            owner.__UnpackFields(bytes);
        }
    }
}
internal static class __BlitzHandles
{
    private static int next;
    private static readonly System.Collections.Generic.Dictionary<int, __BlitzObject> live = new();
    internal static int ToHandle(__BlitzObject value, string location)
    {
        if (value is null || !value.Alive) return 0;
        if (value.HandleId != 0) return value.HandleId;
        if (next == int.MaxValue)
            throw new System.InvalidOperationException(location + ": Object handle identifiers exhausted.");
        var identifier = ++next;
        live.Add(identifier, value);
        value.HandleId = identifier;
        return identifier;
    }
    internal static T FromHandle<T>(int identifier) where T : __BlitzObject =>
        live.TryGetValue(identifier, out var value) && value.Alive && value.GetType() == typeof(T) ? (T)value : null;
    internal static void Release(__BlitzObject value)
    {
        if (value.HandleId == 0) return;
        live.Remove(value.HandleId);
        value.HandleId = 0;
    }
}
internal sealed class __BlitzObjectNode
{
    internal __BlitzObjectNode Previous, Next;
    internal __BlitzObject Value;
    internal System.WeakReference<__BlitzObject> Deleted;
    internal bool Empty => Value is null && !Deleted.TryGetTarget(out _);
}
internal sealed class __BlitzObjectList<T> where T : __BlitzObject, new()
{
    private __BlitzObjectNode head, tail, sweep;
    private int deletedPositions;
    private void Unlink(__BlitzObjectNode node)
    {
        if (node.Value is null) deletedPositions--;
        if (sweep == node) sweep = node.Next;
        if (node.Previous is null) head = node.Next; else node.Previous.Next = node.Next;
        if (node.Next is null) tail = node.Previous; else node.Next.Previous = node.Previous;
        node.Previous = node.Next = null;
    }
    // Bounded housekeeping; a GC alone need not immediately remove position records.
    private void Maintain()
    {
        if (deletedPositions != 0) Sweep();
    }
    private void Sweep()
    {
        for (var budget = 0; budget < 2; budget++)
        {
            sweep ??= head;
            if (sweep is null) return;
            var node = sweep;
            sweep = node.Next;
            if (node.Empty) Unlink(node);
        }
    }
    // Linear diagnostic sweep, used by memory probes; not run for each call.
    internal void Scavenge()
    {
        for (var node = head; node is not null;)
        {
            var next = node.Next;
            if (node.Empty) Unlink(node);
            node = next;
        }
    }
    internal T New()
    {
        Maintain();
        var value = new T();
        var node = new __BlitzObjectNode { Value = value, Previous = tail };
        value.Position = node;
        if (tail is null) head = node; else tail.Next = node;
        tail = node;
        return value;
    }
    private T Find(__BlitzObjectNode node, bool forward)
    {
        while (node is not null)
        {
            if (node.Value is T value) return value;
            var next = forward ? node.Next : node.Previous;
            if (node.Empty) Unlink(node);
            node = next;
        }
        return null;
    }
    internal T First() { Maintain(); return Find(head, true); }
    internal T Last() { Maintain(); return Find(tail, false); }
    internal T Following(T value) { Maintain(); return Find(value.Position.Next, true); }
    internal T Preceding(T value) { Maintain(); return Find(value.Position.Previous, false); }
    internal bool EachFirst(ref T value) { value = First(); return value is not null; }
    internal bool EachNext(ref T value)
    {
        // All linked positions contain a live T until the first deletion.
        value = deletedPositions == 0 ? (T)value.Position.Next?.Value : Following(value);
        return value is not null;
    }
    private void DeleteValue(T value)
    {
        if (value is null || !value.Alive) return;
        __BlitzHandles.Release(value);
        value.Alive = false;
        value.ClearFields();
        value.Position.Deleted = new System.WeakReference<__BlitzObject>(value);
        value.Position.Value = null;
        deletedPositions++;
    }
    internal void Delete(T value) { Maintain(); DeleteValue(value); }
    internal void DeleteEach()
    {
        Maintain();
        for (var node = head; node is not null; node = node.Next)
            if (node.Value is T value) DeleteValue(value);
    }
    internal void Insert(T value, T anchor, bool before, string location)
    {
        Maintain();
        __BlitzObject.Require(value, location); __BlitzObject.Require(anchor, location);
        if (System.Object.ReferenceEquals(value, anchor)) return;
        var node = value.Position;
        var target = anchor.Position;
        Unlink(node);
        var previous = before ? target.Previous : target;
        var next = before ? target : target.Next;
        node.Previous = previous; node.Next = next;
        if (previous is null) head = node; else previous.Next = node;
        if (next is null) tail = node; else next.Previous = node;
    }
}
""";
}
