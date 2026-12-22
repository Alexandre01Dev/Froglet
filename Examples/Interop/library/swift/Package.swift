// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "Contest",
    dependencies: [.package(path: "../build/swift/Scoring")],
    targets: [.executableTarget(name: "Contest", dependencies: ["Scoring"])]
)
