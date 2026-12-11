import Foundation

/// Where the server answering on a local port runs from. It can only be asked the moment a
/// page is captured: tomorrow the same port may be another project's.
nonisolated enum LocalServer {
    /// The folders of whatever listens on `port`, as paths. A server in a Docker container
    /// gives the folder its compose file is in, and one in a git worktree also gives the
    /// repository the worktree belongs to.
    static func folders(port: Int) async -> [String] {
        // One line per fact, each starting with a letter: p the process, c its name.
        guard let listing = await Command.output("/usr/sbin/lsof", ["-nP", "-iTCP:\(port)", "-sTCP:LISTEN", "-Fpc"]) else { return [] }
        var processes: [String] = []
        var inDocker = false
        for line in listing.split(separator: "\n") {
            if line.hasPrefix("p") { processes.append(String(line.dropFirst())) }
            // lsof cuts the name of Docker's own process short.
            if line.hasPrefix("ccom.docke") { inDocker = true }
        }
        if inDocker { return await composeFolders(port: port) }

        var folders: [String] = []
        for process in processes {
            guard let found = await Command.output("/usr/sbin/lsof", ["-a", "-p", process, "-d", "cwd", "-Fn"]),
                  let line = found.split(separator: "\n").first(where: { $0.hasPrefix("n/") })
            else { continue }
            let folder = String(line.dropFirst())
            folders.append(folder)
            if let git = await Command.output("/usr/bin/git", ["-C", folder, "rev-parse", "--path-format=absolute", "--git-common-dir"]),
               git.hasSuffix("/.git") {
                folders.append(String(git.dropLast(5)))
            }
        }
        return folders
    }

    private static func composeFolders(port: Int) async -> [String] {
        // An app opened from the Finder has no shell PATH to find docker by.
        let places = ["/usr/local/bin/docker", "/opt/homebrew/bin/docker", NSHomeDirectory() + "/.docker/bin/docker", NSHomeDirectory() + "/bin/docker"]
        guard let docker = places.first(where: FileManager.default.isExecutableFile) else { return [] }
        let label = #"{{.Label "com.docker.compose.project.working_dir"}}"#
        let found = await Command.output(docker, ["ps", "--filter", "publish=\(port)", "--format", label])
        return found?.split(separator: "\n").map(String.init) ?? []
    }
}
