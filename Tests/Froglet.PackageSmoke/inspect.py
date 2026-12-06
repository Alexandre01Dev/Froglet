#!/usr/bin/env python3
"""Check package identity, dependency pinning, content and analyzer assets before consuming them."""
import pathlib
import sys
import xml.etree.ElementTree as ET
import zipfile

sys.dont_write_bytecode = True
from package_validation import package_path, validate_commit, validate_version

if len(sys.argv) != 6 or sys.argv[4] != "--expected-commit":
    raise SystemExit("Usage: inspect.py FEED VERSION ROOT --expected-commit FULL_SHA")
try:
    version = validate_version(sys.argv[2])
    expected_commit = validate_commit(sys.argv[5])
except ValueError as error:
    raise SystemExit(str(error)) from error
feed, root = pathlib.Path(sys.argv[1]), pathlib.Path(sys.argv[3])


def require(condition, message):
    if not condition:
        raise SystemExit(message)


# Every interface the runtime ships (Froglet/Interfaces/*.fleti: std, then http since the HTTP module), packed as content.
interfaces = sorted(p.name for p in (root / "Froglet/Interfaces").glob("*.fleti"))
require("std.fleti" in interfaces, f"No std.fleti under {root / 'Froglet/Interfaces'}")
packages = {
    "Froglet": {"lib/net10.0/Froglet.dll"} | {f"contentFiles/any/any/Froglet/Interfaces/{name}" for name in interfaces},
    "Froglet.InterfaceModel": {"lib/netstandard2.0/Froglet.InterfaceModel.dll"},
    "Froglet.Sdk": {"analyzers/dotnet/cs/Froglet.Generators.dll",
                    "analyzers/dotnet/cs/Froglet.InterfaceModel.dll",
                    "buildTransitive/Froglet.Sdk.props", "buildTransitive/Froglet.Sdk.targets"},
}
for package_id, entries in packages.items():
    path = package_path(feed, package_id, version)
    with zipfile.ZipFile(path) as archive:
        names = set(archive.namelist())
        require(entries | {"LICENSE-MIT", "LICENSE-APACHE", f"{package_id}.nuspec"} <= names, f"Missing assets in {path}")
        for license_file in ("LICENSE-MIT", "LICENSE-APACHE"):
            require(archive.read(license_file) == (root / license_file).read_bytes(), f"License mismatch in {path}")
        xml = ET.fromstring(archive.read(f"{package_id}.nuspec"))
        ns = {"n": xml.tag[1:].split("}")[0]}
        meta = xml.find("n:metadata", ns)
        require(meta is not None, f"Missing metadata: {path}")
        require(meta.findtext("n:id", namespaces=ns) == package_id, f"Wrong package ID: {path}")
        require(meta.findtext("n:version", namespaces=ns) == version, f"Wrong package version: {path}")
        repository = meta.find("n:repository", ns)
        commit = repository.get("commit", "") if repository is not None else ""
        require(repository is not None and repository.get("type") == "git" and
                commit.lower() == expected_commit,
                f"Wrong or missing repository commit in {path}: expected {expected_commit}, got {commit or '<missing>'}")
        license_node = meta.find("n:license", ns)
        require(license_node is not None and license_node.get("type") == "expression" and
                license_node.text == "MIT OR Apache-2.0", f"Wrong license metadata: {path}")
        require(meta.findtext("n:requireLicenseAcceptance", namespaces=ns) in (None, "false"),
                f"License acceptance required: {path}")
        dependencies = meta.findall(".//n:dependency", ns)
        if package_id == "Froglet":
            group = meta.find("n:dependencies/n:group", ns)
            require(group is not None and group.get("targetFramework") == "net10.0", f"Wrong TFM: {path}")
            require(len(dependencies) == 1 and dependencies[0].get("id") == "Froglet.InterfaceModel" and
                    dependencies[0].get("version") == f"[{version}]", f"Wrong dependency graph: {path}")
            files = meta.findall("n:contentFiles/n:files", ns)
            require(sorted(f.get("include") for f in files) ==
                    [f"any/any/Froglet/Interfaces/{name}" for name in interfaces] and
                    all(f.get("copyToOutput") == "true" for f in files), f"Wrong content metadata: {path}")
            for name in interfaces:
                require(archive.read(f"contentFiles/any/any/Froglet/Interfaces/{name}") ==
                        (root / "Froglet/Interfaces" / name).read_bytes(), f"Wrong {name}: {path}")
        else:
            require(not dependencies, f"Unexpected dependencies: {path}")
with zipfile.ZipFile(package_path(feed, "Froglet.InterfaceModel", version)) as model, \
        zipfile.ZipFile(package_path(feed, "Froglet.Sdk", version)) as sdk:
    require(model.read("lib/netstandard2.0/Froglet.InterfaceModel.dll") ==
            sdk.read("analyzers/dotnet/cs/Froglet.InterfaceModel.dll"),
            "Generator interface-model dependency differs from the runtime package")
print("Package metadata and assets verified.")
