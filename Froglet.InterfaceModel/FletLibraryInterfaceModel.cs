using System;
using System.Collections.Generic;

namespace Froglet.InterfaceModel;

/// <summary>
/// Provides the dependency-free, serializable data model shared by native-interface producers.
/// </summary>
public sealed class FletLibraryInterfaceModel
{
    public FletLibraryInterfaceModel(
        string moduleName,
        string libraryVersion,
        string apiVersion,
        IReadOnlyList<FletInterfaceFunctionModel>? functions = null,
        IReadOnlyList<FletInterfaceEventModel>? events = null,
        IReadOnlyList<FletInterfaceTypeModel>? types = null)
    {
        ModuleName = RequireText(moduleName, nameof(moduleName));
        LibraryVersion = RequireText(libraryVersion, nameof(libraryVersion));
        ApiVersion = RequireText(apiVersion, nameof(apiVersion));
        Functions = Copy(functions);
        Events = Copy(events);
        Types = Copy(types);
    }

    public string ModuleName { get; }

    public string LibraryVersion { get; }

    public string ApiVersion { get; }

    public IReadOnlyList<FletInterfaceFunctionModel> Functions { get; }

    public IReadOnlyList<FletInterfaceEventModel> Events { get; }

    public IReadOnlyList<FletInterfaceTypeModel> Types { get; }

    private static T[] Copy<T>(IReadOnlyList<T>? values)
    {
        if (values is null || values.Count == 0)
        {
            return Array.Empty<T>();
        }

        T[] copy = new T[values.Count];
        for (int index = 0; index < values.Count; index++)
        {
            copy[index] = values[index];
        }
        return copy;
    }

    internal static string RequireText(string value, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("The value cannot be empty or whitespace.", parameterName);
        }
        return value;
    }
}

/// <summary>Describes one parameter in a native function, member, or event contract.</summary>
public sealed class FletInterfaceParameterModel
{
    public FletInterfaceParameterModel(
        string name,
        string typeName,
        bool isOptional = false,
        string? description = null,
        bool isReference = false)
    {
        Name = FletLibraryInterfaceModel.RequireText(name, nameof(name));
        TypeName = FletLibraryInterfaceModel.RequireText(typeName, nameof(typeName));
        if (isOptional && isReference)
        {
            throw new ArgumentException("A reference parameter cannot be optional.", nameof(isReference));
        }
        IsOptional = isOptional;
        Description = description;
        IsReference = isReference;
    }

    public string Name { get; }

    public string TypeName { get; }

    public bool IsOptional { get; }

    public string? Description { get; }

    public bool IsReference { get; }
}

/// <summary>Describes one top-level native function declaration.</summary>
public sealed class FletInterfaceFunctionModel
{
    public FletInterfaceFunctionModel(
        string name,
        string summary,
        string returnTypeName,
        IReadOnlyList<FletInterfaceParameterModel>? parameters = null,
        bool isVariadic = false,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        IReadOnlyList<string>? typeParameters = null)
    {
        Name = FletLibraryInterfaceModel.RequireText(name, nameof(name));
        Summary = FletLibraryInterfaceModel.RequireText(summary, nameof(summary));
        ReturnTypeName = FletLibraryInterfaceModel.RequireText(returnTypeName, nameof(returnTypeName));
        Parameters = CopyParameters(parameters);
        ValidateReferenceParameters(Parameters, allowReference: true, isVariadic: isVariadic);
        IsVariadic = isVariadic;
        RealTimeSafe = realTimeSafe;
        MayAllocate = mayAllocate;
        string[] copy = new string[typeParameters?.Count ?? 0];
        for (int index = 0; index < copy.Length; index++)
            copy[index] = FletLibraryInterfaceModel.RequireText(typeParameters![index], nameof(typeParameters));
        TypeParameters = copy;
    }

    public string Name { get; }

    /// <summary>Reified type parameters, rendered as <c>native fun name&lt;T&gt;(…)</c>; empty for most functions.</summary>
    public IReadOnlyList<string> TypeParameters { get; }

    public string Summary { get; }

    public string ReturnTypeName { get; }

    public IReadOnlyList<FletInterfaceParameterModel> Parameters { get; }

    public bool IsVariadic { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }

    internal static FletInterfaceParameterModel[] CopyParameters(
        IReadOnlyList<FletInterfaceParameterModel>? parameters)
    {
        if (parameters is null || parameters.Count == 0)
        {
            return Array.Empty<FletInterfaceParameterModel>();
        }

        FletInterfaceParameterModel[] copy = new FletInterfaceParameterModel[parameters.Count];
        for (int index = 0; index < parameters.Count; index++)
        {
            copy[index] = parameters[index];
        }
        return copy;
    }

    internal static void ValidateReferenceParameters(
        IReadOnlyList<FletInterfaceParameterModel> parameters,
        bool allowReference,
        bool isVariadic = false)
    {
        for (int index = 0; index < parameters.Count; index++)
        {
            FletInterfaceParameterModel parameter = parameters[index];
            if (!parameter.IsReference)
            {
                continue;
            }
            if (!allowReference)
            {
                throw new ArgumentException("This declaration cannot expose reference parameters.", nameof(parameters));
            }
            if (isVariadic && index == parameters.Count - 1)
            {
                throw new ArgumentException("A variadic parameter cannot be a reference.", nameof(parameters));
            }
        }
    }
}

/// <summary>Describes one native event declaration.</summary>
public sealed class FletInterfaceEventModel
{
    public FletInterfaceEventModel(
        string name,
        string summary,
        IReadOnlyList<FletInterfaceParameterModel>? parameters = null,
        bool isRealTime = false,
        bool mayAllocate = true,
        string emitter = "native host")
    {
        Name = FletLibraryInterfaceModel.RequireText(name, nameof(name));
        Summary = FletLibraryInterfaceModel.RequireText(summary, nameof(summary));
        Parameters = FletInterfaceFunctionModel.CopyParameters(parameters);
        FletInterfaceFunctionModel.ValidateReferenceParameters(Parameters, allowReference: false);
        IsRealTime = isRealTime;
        MayAllocate = mayAllocate;
        Emitter = FletLibraryInterfaceModel.RequireText(emitter, nameof(emitter));
    }

    public string Name { get; }

    public string Summary { get; }

    public IReadOnlyList<FletInterfaceParameterModel> Parameters { get; }

    public bool IsRealTime { get; }

    public bool MayAllocate { get; }

    public string Emitter { get; }
}

/// <summary>Identifies whether a native type member is a method or a property.</summary>
public enum FletInterfaceMemberKind
{
    Method,
    Property
}

/// <summary>Describes one native type member declaration.</summary>
public sealed class FletInterfaceMemberModel
{
    public FletInterfaceMemberModel(
        string name,
        string summary,
        string returnTypeName,
        FletInterfaceMemberKind kind,
        IReadOnlyList<FletInterfaceParameterModel>? parameters = null,
        bool isVariadic = false,
        bool realTimeSafe = false,
        bool mayAllocate = true,
        bool isWritable = false)
    {
        Name = FletLibraryInterfaceModel.RequireText(name, nameof(name));
        Summary = FletLibraryInterfaceModel.RequireText(summary, nameof(summary));
        ReturnTypeName = FletLibraryInterfaceModel.RequireText(returnTypeName, nameof(returnTypeName));
        Kind = kind;
        Parameters = FletInterfaceFunctionModel.CopyParameters(parameters);
        FletInterfaceFunctionModel.ValidateReferenceParameters(
            Parameters,
            allowReference: kind == FletInterfaceMemberKind.Method,
            isVariadic: isVariadic);
        IsVariadic = isVariadic;
        RealTimeSafe = realTimeSafe;
        MayAllocate = mayAllocate;
        IsWritable = isWritable;
    }

    public string Name { get; }

    public string Summary { get; }

    public string ReturnTypeName { get; }

    public FletInterfaceMemberKind Kind { get; }

    public IReadOnlyList<FletInterfaceParameterModel> Parameters { get; }

    public bool IsVariadic { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }

    public bool IsWritable { get; }
}

/// <summary>Describes one native type constructor declaration.</summary>
public sealed class FletInterfaceConstructorModel
{
    public FletInterfaceConstructorModel(
        string summary,
        IReadOnlyList<FletInterfaceParameterModel>? parameters = null,
        bool realTimeSafe = false,
        bool mayAllocate = true)
    {
        Summary = FletLibraryInterfaceModel.RequireText(summary, nameof(summary));
        Parameters = FletInterfaceFunctionModel.CopyParameters(parameters);
        FletInterfaceFunctionModel.ValidateReferenceParameters(Parameters, allowReference: false);
        RealTimeSafe = realTimeSafe;
        MayAllocate = mayAllocate;
    }

    public string Summary { get; }

    public IReadOnlyList<FletInterfaceParameterModel> Parameters { get; }

    public bool RealTimeSafe { get; }

    public bool MayAllocate { get; }
}

/// <summary>Describes one native type and its declared members.</summary>
public sealed class FletInterfaceTypeModel
{
    public FletInterfaceTypeModel(
        string name,
        IReadOnlyList<FletInterfaceMemberModel>? members = null,
        string? summary = null,
        IReadOnlyList<FletInterfaceConstructorModel>? constructors = null)
    {
        Name = FletLibraryInterfaceModel.RequireText(name, nameof(name));
        Summary = summary;
        Members = Copy(members);
        if (constructors is not null && constructors.Count > 1)
        {
            throw new ArgumentException("A native type can declare at most one constructor.", nameof(constructors));
        }
        Constructors = Copy(constructors);
    }

    public string Name { get; }

    public string? Summary { get; }

    public IReadOnlyList<FletInterfaceMemberModel> Members { get; }

    public IReadOnlyList<FletInterfaceConstructorModel> Constructors { get; }

    private static T[] Copy<T>(IReadOnlyList<T>? values)
    {
        if (values is null || values.Count == 0)
        {
            return Array.Empty<T>();
        }

        T[] copy = new T[values.Count];
        for (int index = 0; index < values.Count; index++)
        {
            copy[index] = values[index];
        }
        return copy;
    }
}
