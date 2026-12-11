// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "SnaparioCore",
    platforms: [.macOS(.v26)],
    products: [.library(name: "SnaparioCore", targets: ["SnaparioCore"])],
    targets: [
        .target(name: "SnaparioCore"),
        .testTarget(name: "SnaparioCoreTests", dependencies: ["SnaparioCore"]),
    ]
)
