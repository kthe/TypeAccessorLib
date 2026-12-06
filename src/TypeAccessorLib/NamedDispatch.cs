using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;

namespace TypeAccessorLib;

/// <summary>Compiles named access in bounded groups, keeping first use lazy for wide schemas.</summary>
internal static class NamedDispatch<T> where T : class
{
    private const int MaxMembers = 32;
    private const int BucketCount = 16;
    private const int MaxBucketMembers = 128;
    private const int CharacterSplitThreshold = 12;
    private const int CharacterTableSize = 64;

    private static Lazy<TDelegate>?[] Partition<TDelegate>(TypeAccessor<T> accessor,
        Func<MemberAccessor<T>[], TDelegate> compile)
    {
        var buckets = new Lazy<TDelegate>?[BucketCount];
        foreach (var group in accessor.Members.GroupBy(m => m.Name.Length & (BucketCount - 1)))
        {
            var members = group.ToArray();
            if (members.Length <= MaxBucketMembers)
            {
                buckets[group.Key] = new(() => compile(members));
            }
        }
        return buckets;
    }

    [RequiresDynamicCode("Runtime accessors emit member dispatch.")]
    internal static Func<T, string, object?> Getter(TypeAccessor<T> accessor)
    {
        if (accessor.Members.Count <= MaxMembers)
        {
            return Compile<Func<T, string, object?>>(accessor, accessor.Members, false);
        }
        var buckets = Partition(accessor, members => Compile<Func<T, string, object?>>(accessor, members, false));
        return (target, name) => buckets[name.Length & (BucketCount - 1)] is { } bucket
            ? bucket.Value(target, name)
            : accessor.GetMember(name).Get(target);
    }

    [RequiresDynamicCode("Runtime accessors emit member dispatch.")]
    internal static Action<T, string, object?> Setter(TypeAccessor<T> accessor)
    {
        if (accessor.Members.Count <= MaxMembers)
        {
            return Compile<Action<T, string, object?>>(accessor, accessor.Members, true);
        }
        var buckets = Partition(accessor, members => Compile<Action<T, string, object?>>(accessor, members, true));
        return (target, name, value) =>
        {
            if (buckets[name.Length & (BucketCount - 1)] is { } bucket)
            {
                bucket.Value(target, name, value);
                return;
            }
            accessor.GetMember(name).Set(target, value);
        };
    }

    [RequiresDynamicCode("Runtime accessors emit member dispatch.")]
    private static TDelegate Compile<TDelegate>(TypeAccessor<T> accessor, IReadOnlyList<MemberAccessor<T>> members,
        bool write) where TDelegate : Delegate
    {
        // Arg 0 is bound to the accessor for the error path. Args 1..3 are target, name, value.
        var method = new DynamicMethod(write ? "SetNamed" : "GetNamed", write ? typeof(void) : typeof(object),
            write ? [typeof(TypeAccessor<T>), typeof(T), typeof(string), typeof(object)]
                  : [typeof(TypeAccessor<T>), typeof(T), typeof(string)],
            typeof(NamedDispatch<T>).Module, skipVisibility: true);
        var il = method.GetILGenerator();
        var miss = il.DefineLabel();
        var groups = members.Where(m => write ? m.CanWrite : m.CanRead)
            .GroupBy(m => m.Name.Length).OrderBy(g => g.Key)
            .Select(g => (Length: g.Key, Members: g.ToArray())).ToArray();
        var labels = groups.Select(_ => il.DefineLabel()).ToArray();
        EmitLengthSwitch(il, groups.Select(g => g.Length).ToArray(), labels, miss,
            groups.Length == 1 && groups[0].Members.Length >= CharacterSplitThreshold);
        for (int i = 0; i < groups.Length; i++)
        {
            il.MarkLabel(labels[i]);
            EmitNameGroup(il, groups[i].Members, write, miss, depth: 0);
        }

        // Reuse the public lookup for missing, unreadable and unwritable names.
        il.MarkLabel(miss);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Callvirt, ((Func<string, MemberAccessor<T>>)accessor.GetMember).Method);
        il.Emit(OpCodes.Ldarg_1);
        if (write) il.Emit(OpCodes.Ldarg_3);
        il.Emit(OpCodes.Callvirt, typeof(MemberAccessor<T>).GetMethod(write ? nameof(MemberAccessor<T>.Set) : nameof(MemberAccessor<T>.Get))!);
        il.Emit(OpCodes.Ret);
        return method.CreateDelegate<TDelegate>(accessor);
    }

    private static void EmitNameGroup(ILGenerator il, MemberAccessor<T>[] members, bool write, Label miss, int depth)
    {
        if (depth < 2 && members.Length >= CharacterSplitThreshold &&
            FindCharacterSplit(members) is (int position, char first, char last))
        {
            // The length check dominates this read. Exact equality still guards each leaf.
            var groups = members.GroupBy(m => m.Name[position]).ToArray();
            var labels = groups.Select(_ => il.DefineLabel()).ToArray();
            var table = new Label[last - first + 1];
            Array.Fill(table, miss);
            for (int i = 0; i < groups.Length; i++)
            {
                table[groups[i].Key - first] = labels[i];
            }

            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldc_I4, position);
            il.Emit(OpCodes.Callvirt, typeof(string).GetProperty("Chars")!.GetMethod!);
            il.Emit(OpCodes.Ldc_I4, (int)first);
            il.Emit(OpCodes.Sub);
            il.Emit(OpCodes.Switch, table);
            il.Emit(OpCodes.Br, miss);
            for (int i = 0; i < groups.Length; i++)
            {
                il.MarkLabel(labels[i]);
                EmitNameGroup(il, groups[i].ToArray(), write, miss, depth + 1);
            }
            return;
        }

        // Skip a long linear search if the strings could not be separated cheaply.
        if (members.Length <= MaxMembers)
        {
            foreach (var member in members)
            {
                var next = il.DefineLabel();
                il.Emit(OpCodes.Ldarg_2);
                il.Emit(OpCodes.Ldstr, member.Name);
                il.Emit(OpCodes.Call, ((Func<string?, string?, bool>)string.Equals).Method);
                il.Emit(OpCodes.Brfalse, next);
                EmitAccess(il, member, write);
                il.Emit(OpCodes.Ret);
                il.MarkLabel(next);
            }
        }
        il.Emit(OpCodes.Br, miss);
    }

    private static (int Position, char First, char Last)? FindCharacterSplit(MemberAccessor<T>[] members)
    {
        int length = members[0].Name.Length;
        const int edge = 16;
        int bestMaxGroupSize = members.Length - members.Length / 4;
        (int, char, char)? best = null;
        Span<int> counts = stackalloc int[CharacterTableSize];
        // Inspect both ends of long names while bounding work spent building the switch.
        for (int i = 0; i < Math.Min(length, 2 * edge); i++)
        {
            int position = length > 2 * edge && i >= edge ? length - 2 * edge + i : i;
            char first = char.MaxValue;
            char last = char.MinValue;
            foreach (var member in members)
            {
                char c = member.Name[position];
                if (c < first) first = c;
                if (c > last) last = c;
            }
            if (first == last || last - first >= CharacterTableSize)
            {
                continue;
            }

            counts.Clear();
            int largest = 0;
            foreach (var member in members)
            {
                largest = Math.Max(largest, ++counts[member.Name[position] - first]);
            }
            if (largest < bestMaxGroupSize)
            {
                bestMaxGroupSize = largest;
                best = (position, first, last);
            }
        }
        return best;
    }

    private static void EmitLengthSwitch(ILGenerator il, int[] lengths, Label[] labels, Label miss, bool requireLength)
    {
        // One length group needs only the full ordinal checks. For sparse lengths,
        // compare the bounded list instead of emitting a table proportional to a name's length.
        if (lengths.Length == 0 || (lengths.Length == 1 && !requireLength)) return;
        il.Emit(OpCodes.Ldarg_2);
        il.Emit(OpCodes.Callvirt, typeof(string).GetProperty(nameof(string.Length))!.GetMethod!);
        if (lengths.Length == 1)
        {
            il.Emit(OpCodes.Ldc_I4, lengths[0]);
            il.Emit(OpCodes.Bne_Un, miss);
            return;
        }
        int span = lengths[^1] - lengths[0];
        if (span <= MaxMembers * 2)
        {
            var table = Enumerable.Repeat(miss, span + 1).ToArray();
            for (int i = 0; i < lengths.Length; i++) table[lengths[i] - lengths[0]] = labels[i];
            il.Emit(OpCodes.Ldc_I4, lengths[0]);
            il.Emit(OpCodes.Sub);
            il.Emit(OpCodes.Switch, table);
        }
        else
        {
            var length = il.DeclareLocal(typeof(int));
            il.Emit(OpCodes.Stloc, length);
            for (int i = 0; i < lengths.Length; i++)
            {
                il.Emit(OpCodes.Ldloc, length);
                il.Emit(OpCodes.Ldc_I4, lengths[i]);
                il.Emit(OpCodes.Beq, labels[i]);
            }
        }
        il.Emit(OpCodes.Br, miss);
    }

    private static void EmitAccess(ILGenerator il, MemberAccessor<T> member, bool write)
    {
        il.Emit(OpCodes.Ldarg_1);
        if (write)
        {
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(member.ValueType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, member.ValueType);
        }
        if (member.ReflectionMember is PropertyInfo property)
        {
            il.Emit(OpCodes.Callvirt, write ? property.SetMethod! : property.GetMethod!);
        }
        else
        {
            var field = (FieldInfo)member.ReflectionMember;
            if (field.GetRequiredCustomModifiers().Contains(typeof(IsVolatile))) il.Emit(OpCodes.Volatile);
            il.Emit(write ? OpCodes.Stfld : OpCodes.Ldfld, field);
        }
        if (!write && member.ValueType.IsValueType) il.Emit(OpCodes.Box, member.ValueType);
    }
}
