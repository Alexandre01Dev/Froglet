# Froglet.Sdk

`Froglet.Sdk` generates strongly typed C# bindings for exported Froglet classes and globals during Rider design-time
builds and ordinary `dotnet build` invocations.

The package automatically reads `Scripts/**/*.flet`. Projects may set `FrogletScriptRoot` and
`FrogletGeneratedNamespace` to customize discovery and generated namespaces. Set `EnableFrogletGenerator` to
`false` to disable generation.

The generated code requires the Froglet runtime assembly, which FrogEngine project templates reference through
`Core`.
