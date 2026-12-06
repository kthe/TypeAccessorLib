using System.Reflection;
using System.Reflection.Emit;

namespace TypeAccessorLib.Tests;

public class NamedDispatchTests
{
    [Fact]
    public void RuntimeNamesUseFullOrdinalEqualityAndVirtualDispatch()
    {
        var row = new DerivedRow();
        var accessor = TypeAccessor.Create(typeof(Row));
        accessor.Set(row, new string("Code".AsSpan()), 10);
        accessor.Set(row, new string("code".AsSpan()), 20);
        Assert.Equal(11, accessor.Get(row, "Code"));
        Assert.Equal(20, accessor.Get(row, "code"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Get(row, "CoDe"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Set(row, "coda", 0));
        Assert.Throws<ArgumentNullException>(() => accessor.Get(row, null!));
        Assert.Throws<KeyNotFoundException>(() => accessor.Set(null!, "missing", 0));
        Assert.Throws<InvalidCastException>(() => accessor.Get(new object(), "Code"));
        Assert.Throws<NullReferenceException>(() => accessor.Set(row, "Code", null));
    }

    [Fact]
    public void EmptyAndReadOnlySchemasRetainTheirErrors()
    {
        var empty = TypeAccessor.Create<object>();
        Assert.Throws<KeyNotFoundException>(() => empty.Get(new object(), "Name"));
        var accessor = TypeAccessor.Create<ReadOnly>();
        Assert.Throws<InvalidOperationException>(() => accessor.Set(new ReadOnly(), "Value", 4));
    }

    [Fact]
    public void ConcurrentFirstNamedAccessUsesTheRightInstance()
    {
        var accessor = TypeAccessor.Create(typeof(ConcurrentRow));
        Parallel.For(0, 100, i =>
        {
            var row = new ConcurrentRow();
            accessor.Set(row, "Value", i);
            Assert.Equal(i, accessor.Get(row, "Value"));
        });
    }

    [Theory]
    [InlineData(33)]
    [InlineData(129)]
    public void WideSchemasHandleDenseBucketsAndLengthCollisions(int count)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("WideRowTest"), AssemblyBuilderAccess.RunAndCollect);
        var type = assembly.DefineDynamicModule("Rows").DefineType("WideRow", TypeAttributes.Public);
        for (int i = 0; i < count; i++)
        {
            type.DefineField($"F{i:D3}", typeof(int), FieldAttributes.Public);
        }
        // Lengths 4 and 20 share a dispatch bucket.
        string longer = new('X', 20);
        string sparse = new('Z', 100);
        type.DefineField("Name", typeof(string), FieldAttributes.Public);
        type.DefineField(longer, typeof(string), FieldAttributes.Public);
        type.DefineField(sparse, typeof(int), FieldAttributes.Public);
        var rowType = type.CreateType()!;
        var row = Activator.CreateInstance(rowType)!;
        var accessor = TypeAccessor.Create(rowType);
        accessor.Set(row, "F032", 19);
        accessor.Set(row, "Name", "short");
        accessor.Set(row, longer, "long");
        accessor.Set(row, sparse, 101);
        Assert.Equal(101, accessor.Get(row, sparse));
        Assert.Equal(19, accessor.Get(row, "F032"));
        Assert.Equal("short", accessor.Get(row, "Name"));
        Assert.Equal("long", accessor.Get(row, new string(longer.AsSpan())));
        Assert.Throws<KeyNotFoundException>(() => accessor.Get(row, "F999"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Get(row, "F03"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Get(row, "F0320"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Set(row, "G032", 0));
        Assert.Equal(19, accessor.Get(row, "F032"));
        Assert.Throws<KeyNotFoundException>(() => accessor.Set(row, "name", 0));
    }

    [Fact]
    public void FirstTypedResolutionPublishesOneAccessor()
    {
        var member = TypeAccessor.Create<TypedRow>().GetMember("Value");
        var resolved = new MemberAccessor<TypedRow, int>[64];
        Parallel.For(0, resolved.Length, i => resolved[i] = member.As<int>());
        Assert.All(resolved, value => Assert.Same(resolved[0], value));
        Assert.Throws<ArgumentException>(() => member.As<object>());
    }

    public sealed class TypedRow { public int Value { get; set; } }

    [Fact]
    public void EmittedCallsSupportPrivateDeclaringTypesAndInheritedInterfaces()
    {
        var row = new Hidden();
        var hidden = TypeAccessor.Create<Hidden>();
        hidden.Set(row, "Revision", 3);
        Assert.Equal(3, hidden.Get(row, "Revision"));
        var accessor = TypeAccessor.Create(typeof(IChild));
        accessor.Set(row, "Value", 7);
        Assert.Equal(7, accessor.Get(row, "Value"));
        Assert.Same(row.Failure, Assert.Throws<ApplicationException>(() => accessor.Get(row, "Throwing")));
        Assert.Same(row.Failure, Assert.Throws<ApplicationException>(() => accessor.Set(row, "Throwing", 0)));
    }

    private interface IParent { int Value { get; set; } }
    private interface IChild : IParent { int Throwing { get; set; } }
    private sealed class Hidden : IChild
    {
        public volatile int Revision = 0;
        public int Value { get; set; }
        public ApplicationException Failure { get; } = new("test");
        public int Throwing { get => throw Failure; set => throw Failure; }
    }

    [Fact]
    public void RuntimeTypedReadsPreserveErrorsAndNullableValues()
    {
        var row = new TypedRuntimeRow { Optional = 14 };
        var accessor = TypeAccessor.Create(typeof(TypedRuntimeRow));
        Assert.Equal(14, accessor.Get<int?>(row, "Optional"));
        row.Optional = null;
        Assert.Null(accessor.Get<int?>(row, "Optional"));
        Assert.Throws<ArgumentException>(() => accessor.Get<int>(row, "Optional"));
        Assert.Throws<ArgumentException>(() => accessor.Get<int>(null!, "Optional"));
        Assert.Throws<ArgumentNullException>(() => accessor.Get<int?>(null!, "Optional"));
        Assert.Throws<InvalidCastException>(() => accessor.Get<int?>(new object(), "Optional"));
    }

    private sealed class TypedRuntimeRow { public int? Optional { get; set; } }

    [Fact]
    public void FirstNamedReadAndPromotedReadPropagateTheOriginalExceptionOnce()
    {
        var row = new ThrowingRow();
        var accessor = TypeAccessor.Create(typeof(ThrowingRow));
        for (int i = 1; i <= 3; i++)
        {
            Assert.Same(row.Failure, Assert.Throws<ApplicationException>(() => accessor.Get(row, "Value")));
            Assert.Equal(i, row.Reads);
        }
    }

    private sealed class ThrowingRow
    {
        public int Reads { get; private set; }
        public ApplicationException Failure { get; } = new("test");

        public int Value
        {
            get
            {
                Reads++;
                throw Failure;
            }
        }
    }

    public class Row
    {
        public virtual int Code { get; set; }
        public int code;
    }

    public sealed class DerivedRow : Row
    {
        public override int Code { get => base.Code + 1; set => base.Code = value; }
    }

    public sealed class ReadOnly { public int Value => 1; }
    public sealed class ConcurrentRow { public int Value { get; set; } }
}
