// swift-tools-version:5.9
import PackageDescription

let package = Package(
    name: "wingmate",
    platforms: [.macOS(.v14)],
    targets: [
        .target(name: "WingmateCore"),
        .executableTarget(name: "wingmate", dependencies: ["WingmateCore"]),
        // Starts Wingmate.app under its own macOS permissions.
        .executableTarget(name: "wingmate-launch"),
        // A tiny window used by scripts/e2e.py, so tests never touch real apps.
        .executableTarget(name: "fixture"),
        .testTarget(name: "WingmateCoreTests", dependencies: ["WingmateCore"]),
    ]
)
