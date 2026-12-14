namespace Server.Core.Common;

public interface IVersionedEntity
{
    int Version { get; set; }
}
