namespace TestCore.Attributes;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class TagAttribute : Attribute
{
    public string Value { get; }

    public TagAttribute(string value)
    {
        Value = value;
    }
}
