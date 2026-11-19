#!/usr/bin/env python3
"""Check package identity, dependency pinning, content and analyzer assets before consuming them."""
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

feed = pathlib.Path(sys.argv[1])
version = sys.argv[2]
root = pathlib.Path(sys.argv[3])


def require(condition, message):
    if not condition:
        raise SystemExit(message)


packages = {
    "Froglet": {"lib/net10.0/Froglet.dll", "contentFiles/any/any/Froglet/Interfaces/std.fleti"},
    "Froglet.InterfaceModel": {"lib/netstandard2.0/Froglet.InterfaceModel.dll"},
    "Froglet.Sdk": {"analyzers/dotnet/cs/Froglet.Generators.dll",
                    "analyzers/dotnet/cs/Froglet.InterfaceModel.dll",
                    "buildTransitive/Froglet.Sdk.props", "buildTransitive/Froglet.Sdk.targets"},
}
for package_id, entries in packages.items():
    path = feed / f"{package_id}.{version}.nupkg"
    with zipfile.ZipFile(path) as archive:
        names = set(archive.namelist())
        require(entries | {"LICENSE", f"{package_id}.nuspec"} <= names, f"Missing assets in {path}")
        require(archive.read("LICENSE") == (root / "LICENSE").read_bytes(), f"License mismatch in {path}")
        xml = ET.fromstring(archive.read(f"{package_id}.nuspec"))
        ns = {"n": xml.tag[1:].split("}")[0]}
        meta = xml.find("n:metadata", ns)
        require(meta is not None, f"Missing metadata: {path}")
        require(meta.findtext("n:id", namespaces=ns) == package_id, f"Wrong package ID: {path}")
        require(meta.findtext("n:version", namespaces=ns) == version, f"Wrong package version: {path}")
        license_node = meta.find("n:license", ns)
        require(license_node is not None and license_node.get("type") == "file" and
                license_node.text == "LICENSE", f"Wrong license metadata: {path}")
        require(meta.findtext("n:requireLicenseAcceptance", namespaces=ns) == "true",
                f"License acceptance not required: {path}")
        dependencies = meta.findall(".//n:dependency", ns)
        if package_id == "Froglet":
            group = meta.find("n:dependencies/n:group", ns)
            require(group is not None and group.get("targetFramework") == "net10.0", f"Wrong TFM: {path}")
            require(len(dependencies) == 1 and dependencies[0].get("id") == "Froglet.InterfaceModel" and
                    dependencies[0].get("version") == f"[{version}]", f"Wrong dependency graph: {path}")
            content = meta.find("n:contentFiles/n:files", ns)
            require(content is not None and content.get("include") == "any/any/Froglet/Interfaces/std.fleti" and
                    content.get("copyToOutput") == "true", f"Wrong content metadata: {path}")
            require(archive.read("contentFiles/any/any/Froglet/Interfaces/std.fleti") ==
                    (root / "Froglet/Interfaces/std.fleti").read_bytes(), f"Wrong std.fleti: {path}")
        else:
            require(not dependencies, f"Unexpected dependencies: {path}")
with zipfile.ZipFile(feed / f"Froglet.InterfaceModel.{version}.nupkg") as model, \
        zipfile.ZipFile(feed / f"Froglet.Sdk.{version}.nupkg") as sdk:
    require(model.read("lib/netstandard2.0/Froglet.InterfaceModel.dll") ==
            sdk.read("analyzers/dotnet/cs/Froglet.InterfaceModel.dll"),
            "Generator interface-model dependency differs from the runtime package")
print("Package metadata and assets verified.")
