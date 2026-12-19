namespace POE2Radar.Core.Domain;

public readonly record struct AreaIdentity(string Code, uint Hash)
{
    public static readonly AreaIdentity Empty = new("", 0);

    public bool IsValid => Hash != 0 || !string.IsNullOrEmpty(Code);
}
