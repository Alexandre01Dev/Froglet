namespace Froglet.Hosting;

public interface IFletModule
{
    FletModuleInfo Info { get; }

    void Register(FletModuleBuilder module);
}
