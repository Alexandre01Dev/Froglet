// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "app",
    dependencies: [.package(path: "../out/swift/Club"), .package(path: "../out/swift/Words")],
    targets: [
        .executableTarget(name: "app", dependencies: ["Club", "Words", "CBlocks"]),
        .target(name: "CBlocks", dependencies: ["Club"]),
    ]
)
