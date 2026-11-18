namespace Froglet.Bytecode;

/// <summary>Location of a captured cell in the enclosing activation or module initializer.</summary>
public enum FletCaptureSource : byte
{
    Local,
    Upvalue,
    Global
}

/// <summary>A closure's cell binding, indexed in the enclosing frame.</summary>
public sealed record FletCapture(FletCaptureSource Source, int Slot);
