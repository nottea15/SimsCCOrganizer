namespace SimsModManager.Core.Packages;

/// <summary>
/// A resource key inside a .package: Type, Group, Instance. Our own type so the rest of the codebase
/// doesn't depend on LlamaLogic's. Two packages containing the same TGI conflict: only one wins in-game.
/// </summary>
public readonly record struct Tgi(uint Type, uint Group, ulong Instance)
{
    public override string ToString() => $"{Type:X8}:{Group:X8}:{Instance:X16}";
}
