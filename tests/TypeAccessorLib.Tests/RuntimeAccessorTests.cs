namespace TypeAccessorLib.Tests;

public class RuntimeAccessorTests
{
    [Fact]
    public void RuntimeAccessorUsesSharedMetadataAndSupportsReadsAndWrites()
    {
        RuntimeTypeAccessor accessor = TypeAccessor.Create(typeof(Person));
        var person = new Person();
        RuntimeMemberAccessor name = accessor.GetMember(nameof(Person.Name));

        accessor.Set(person, nameof(Person.Name), "Ada");
        Assert.Equal("Ada", name.Get(person));
        Assert.Equal("Ada", accessor.Get<string>(person, nameof(Person.Name)));
        Assert.Throws<ArgumentException>(() => accessor.Get<object>(person, nameof(Person.Name)));
        Assert.Equal(typeof(string), name.ValueType);
        Assert.True(name.CanRead);
        Assert.True(name.CanWrite);
        Assert.Same(name, accessor.GetMember(nameof(Person.Name)));
        Assert.Same(accessor, TypeAccessor.Create(typeof(Person)));
        Assert.Equal("Ada", TypeAccessor.Create<Person>().Get<string>(person, nameof(Person.Name)));
        Assert.Throws<InvalidCastException>(() => accessor.Get(new object(), nameof(Person.Name)));
        Assert.Throws<ArgumentNullException>(() => accessor.Get(null!, nameof(Person.Name)));
        Assert.Throws<KeyNotFoundException>(() => accessor.Get(person, "name"));
    }

    [Fact]
    public void RuntimeTypeValidationAndAmbiguitiesAreExplicit()
    {
        Assert.Throws<ArgumentNullException>(() => TypeAccessor.Create(null!));
        Assert.Throws<ArgumentException>(() => TypeAccessor.Create(typeof(int)));
        Assert.Throws<ArgumentException>(() => TypeAccessor.Create(typeof(List<>)));
        Assert.Throws<ArgumentException>(() => TypeAccessor.Create(typeof(int).MakeByRefType()));
        Assert.Throws<ArgumentException>(() => TypeAccessor.Create(typeof(void)));
        Assert.Throws<InvalidOperationException>(() => TypeAccessor.Create(typeof(TypeAccessorTests.Ambiguous)));
    }

    [Fact]
    public void ConstructorsArePublicParameterlessAndPreserveExceptions()
    {
        RuntimeTypeAccessor person = TypeAccessor.Create(typeof(Person));
        Assert.True(person.CanCreate);
        Assert.IsType<Person>(person.CreateInstance());
        Assert.NotSame(person.CreateInstance(), person.CreateInstance());

        RuntimeTypeAccessor noDefault = TypeAccessor.Create(typeof(NoDefault));
        Assert.False(noDefault.CanCreate);
        Assert.Throws<InvalidOperationException>(() => noDefault.CreateInstance());

        RuntimeTypeAccessor abstraction = TypeAccessor.Create(typeof(IDisposable));
        Assert.False(abstraction.CanCreate);
        Assert.Throws<InvalidOperationException>(() => abstraction.CreateInstance());

        RuntimeTypeAccessor throwing = TypeAccessor.Create(typeof(ThrowingConstructor));
        Assert.Throws<ConstructorFailure>(() => throwing.CreateInstance());
    }

    [Fact]
    public void ParameterizedConstructorsRequireOneCompatibleMatch()
    {
        RuntimeTypeAccessor accessor = TypeAccessor.Create(typeof(NoDefault));
        var result = Assert.IsType<NoDefault>(accessor.CreateInstance(42));
        Assert.Equal(42, result.Value);
        Assert.Throws<InvalidOperationException>(() => accessor.CreateInstance("42"));
        Assert.Throws<InvalidOperationException>(() => accessor.CreateInstance(new object?[] { null }));
        Assert.Throws<ArgumentNullException>(() => accessor.CreateInstance((object?[])null!));

        RuntimeTypeAccessor ambiguous = TypeAccessor.Create(typeof(Overloaded));
        Assert.Throws<InvalidOperationException>(() => ambiguous.CreateInstance("text"));
        Assert.Throws<InvalidOperationException>(() => ambiguous.CreateInstance(new object?[] { null }));
        Assert.Throws<ConstructorFailure>(() => TypeAccessor.Create(typeof(ThrowsWithArgument)).CreateInstance(1));
    }

    [Fact]
    public void NestedPathsReadAndWriteWithOneGetterCallPerLevel()
    {
        var root = new Root();
        MemberPath path = TypeAccessor.Create<Root>().GetPath("Child.Name");
        Assert.True(path.CanRead);
        Assert.True(path.CanWrite);
        Assert.Equal(typeof(string), path.ValueType);

        path.Set(root, "Grace");
        Assert.Equal(1, root.Reads);
        Assert.Equal("Grace", path.Get<string>(root));
        Assert.Equal(2, root.Reads);
        Assert.Throws<ArgumentException>(() => path.Get<object>(root));
        Assert.Throws<InvalidCastException>(() => path.Get(new object()));
    }

    [Fact]
    public void PathValidationAndMissingObjectsAreExplicit()
    {
        RuntimeTypeAccessor accessor = TypeAccessor.Create(typeof(Root));
        Assert.Throws<ArgumentNullException>(() => accessor.GetPath(null!));
        Assert.Throws<ArgumentException>(() => accessor.GetPath(""));
        Assert.Throws<ArgumentException>(() => accessor.GetPath(".Name"));
        Assert.Throws<ArgumentException>(() => accessor.GetPath("Child..Name"));
        Assert.Throws<ArgumentException>(() => accessor.GetPath(new string('x', 4097)));
        Assert.Throws<ArgumentException>(() => accessor.GetPath(string.Join(".", Enumerable.Repeat("Child", 65))));
        Assert.Throws<KeyNotFoundException>(() => accessor.GetPath("Child.Missing"));
        Assert.Throws<ArgumentException>(() => accessor.GetPath("Reads.ToString"));
        Assert.Throws<InvalidOperationException>(() => accessor.GetPath("WriteOnly.Name"));

        MemberPath path = accessor.GetPath("Maybe.Name");
        var root = new Root();
        Assert.Throws<InvalidOperationException>(() => path.Get(root));
        Assert.Throws<InvalidOperationException>(() => path.Set(root, "Ada"));
    }

    [Fact]
    public void ReadOnlyPathsDoNotEvaluateIntermediateGettersOnWrite()
    {
        var root = new Root();
        MemberPath path = TypeAccessor.Create<Root>().GetPath("Child.ReadOnly");

        Assert.False(path.CanWrite);
        Assert.Throws<InvalidOperationException>(() => path.Set(root, "x"));
        Assert.Equal(0, root.Reads);
    }

    [Fact]
    public void RuntimeAccessorIsSharedAcrossThreads()
    {
        RuntimeTypeAccessor expected = TypeAccessor.Create(typeof(Person));
        Parallel.For(0, 1000, i =>
        {
            RuntimeTypeAccessor accessor = TypeAccessor.Create(typeof(Person));
            var person = new Person();
            accessor.Set(person, nameof(Person.Name), i.ToString());
            Assert.Same(expected, accessor);
            Assert.Equal(i.ToString(), accessor.Get(person, nameof(Person.Name)));
        });
    }

    public sealed class Person
    {
        public string Name { get; set; } = "";
    }

    public sealed class NoDefault
    {
        public NoDefault(int value) => Value = value;
        public int Value { get; }
    }

    public sealed class ConstructorFailure : Exception
    {
    }

    public sealed class ThrowingConstructor
    {
        public ThrowingConstructor() => throw new ConstructorFailure();
    }

    public sealed class ThrowsWithArgument
    {
        public ThrowsWithArgument(int value) => throw new ConstructorFailure();
    }

    public sealed class Overloaded
    {
        public Overloaded(string value) { }
        public Overloaded(object value) { }
    }

    public sealed class Root
    {
        private readonly Child _child = new();
        public int Reads { get; private set; }
        public Child Child
        {
            get
            {
                Reads++;
                return _child;
            }
        }

        public Child? Maybe { get; set; }
        public Child WriteOnly { set => Maybe = value; }
    }

    public sealed class Child
    {
        public string Name { get; set; } = "";
        public string ReadOnly => Name;
    }
}
