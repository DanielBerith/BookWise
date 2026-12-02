using BookWise.Domain.Common;

namespace BookWise.Domain.Resources;

/// <summary>A kind of resource, such as a meeting room or a pool vehicle; free slots are searched per type.</summary>
public sealed class ResourceType : Entity
{
    public const string EntityName = "Resource type";
    public const int CodeMaxLength = 20;
    public const int NameMaxLength = 100;

    private ResourceType()
    {
    }

    public ResourceType(string code, string name, DateTimeOffset now)
    {
        Code = Guard.Code(code, "Code", CodeMaxLength);
        Name = Guard.Text(name, "Name", NameMaxLength);
        CreatedAt = now;
    }

    public string Code { get; private set; } = string.Empty;

    public string Name { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public void Rename(string name) => Name = Guard.Text(name, "Name", NameMaxLength);
}
