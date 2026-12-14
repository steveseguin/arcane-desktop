// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "ArcaneDesktop",
    platforms: [.macOS(.v14)],
    targets: [
        .executableTarget(name: "ArcaneDesktop"),
        .testTarget(name: "ArcaneTests", dependencies: ["ArcaneDesktop"])
    ]
)
