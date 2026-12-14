import AppKit
import SnaparioCore

/// The folders there are to sort captures by.
enum ProjectFolders {
    /// The folders that hold projects: those the person chose, or else those found.
    static var roots: [URL] {
        #if DEBUG
        // The click-through check keeps to itself.
        if SelfCheck.isOn { return [SelfCheck.folder.appendingPathComponent("Projects", isDirectory: true)] }
        // SNAPARIO_PROJECTS=<folder> looks for projects somewhere else, for scripted checks.
        if let other = ProcessInfo.processInfo.environment["SNAPARIO_PROJECTS"] {
            return [URL(fileURLWithPath: other, isDirectory: true)]
        }
        #endif
        return chosen.isEmpty ? found : chosen
    }

    /// The ones the person chose. Set to none, they are found again.
    static var chosen: [URL] {
        get { (UserDefaults.standard.stringArray(forKey: Setting.projectFolders) ?? []).map { URL(fileURLWithPath: $0, isDirectory: true) } }
        set { UserDefaults.standard.set(newValue.isEmpty ? nil : newValue.map(\.path), forKey: Setting.projectFolders) }
    }

    /// Everyone keeps them somewhere else, so they are told by what is in them: three
    /// repositories side by side. Two can be one project's frontend and backend.
    nonisolated private static let found: [URL] = {
        let home = FileManager.default.homeDirectoryForCurrentUser
        func holders(in folder: URL, deeper: Bool) -> [URL] {
            guard !isRepository(folder) else { return [] }
            let inside = folders(in: folder)
            if inside.lazy.filter(isRepository).prefix(3).count == 3 { return [folder] }
            return deeper ? inside.flatMap { holders(in: $0, deeper: false) } : []
        }
        // macOS asks the person before an app may look in these, which must not happen out of
        // the blue. A projects folder in there can be chosen in Settings.
        let guarded: Set = ["Desktop", "Documents", "Downloads", "Library", "Movies", "Music", "Pictures", "Public"]
        return folders(in: home)
            .filter { !guarded.contains($0.lastPathComponent) && !$0.resolvingSymlinksInPath().path.hasPrefix(home.path + "/Library") }
            .flatMap { holders(in: $0, deeper: true) }
    }()

    /// Read anew each time, so a folder made a minute ago is already a project.
    static func all() -> [Project] {
        roots.flatMap(folders).compactMap { folder in
            let name = folder.lastPathComponent
            // Where old and unfinished things go, which no capture is "from".
            guard name != "archive", !name.hasPrefix("untitled") else { return nil }
            // A project's repositories may sit one level down, as a frontend and a backend do.
            let repositories = ([folder] + folders(in: folder)).flatMap(remotes)
            return Project(name: name, folder: folder.path, repositories: repositories, distinctive: isDistinctive(name))
        }
    }

    /// The project something in `folder` is from: the one it lies in, or else the repository
    /// it is part of, wherever that is kept.
    static func project(at folder: String, among projects: [Project]) -> String? {
        // The system gives real paths, and a projects folder may be a link to another disk.
        let projects = projects.map { project in
            var project = project
            project.folder = project.folder.map(real)
            return project
        }
        if let found = projects.project(containing: real(folder)) { return found }
        guard let repository = repository(holding: folder).map(real) else { return nil }
        // A worktree can be anywhere, with its repository among the projects.
        if let found = projects.project(containing: repository) { return found }
        let home = real(NSHomeDirectory()) + "/"
        // What is in a projects folder and yet no project was left out on purpose, and what is
        // hidden is a tool's own.
        guard repository.hasPrefix(home), !roots.contains(where: { repository.hasPrefix(real($0.path) + "/") }),
              !repository.dropFirst(home.count).split(separator: "/").contains(where: { $0.hasPrefix(".") })
        else { return nil }
        return (repository as NSString).lastPathComponent
    }

    /// A path with every link in it followed.
    private static func real(_ path: String) -> String {
        guard let found = realpath(path, nil) else { return path }
        defer { free(found) }
        return String(cString: found)
    }

    /// The repository a folder is in. For one in a worktree, the repository that belongs to.
    private static func repository(holding folder: String) -> String? {
        let home = FileManager.default.homeDirectoryForCurrentUser.path
        var place = URL(fileURLWithPath: folder, isDirectory: true).standardizedFileURL
        while place.path != home, place.path != "/" {
            let git = place.appendingPathComponent(".git")
            var isFolder: ObjCBool = false
            if FileManager.default.fileExists(atPath: git.path, isDirectory: &isFolder) {
                // A worktree has a file there instead: "gitdir: <repository>/.git/worktrees/<name>".
                guard !isFolder.boolValue, let link = try? String(contentsOf: git, encoding: .utf8),
                      link.hasPrefix("gitdir: /"), let end = link.range(of: "/.git/worktrees/")
                else { return place.path }
                return String(link[..<end.lowerBound].dropFirst(8))
            }
            place.deleteLastPathComponent()
        }
        return nil
    }

    nonisolated private static func isRepository(_ folder: URL) -> Bool {
        FileManager.default.fileExists(atPath: folder.appendingPathComponent(".git").path)
    }

    nonisolated private static func folders(in folder: URL) -> [URL] {
        let all = (try? FileManager.default.contentsOfDirectory(
            at: folder, includingPropertiesForKeys: [.isDirectoryKey], options: .skipsHiddenFiles)) ?? []
        return all.filter { (try? $0.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true }
    }

    /// Where the repository in this folder was cloned from.
    private static func remotes(of folder: URL) -> [String] {
        guard let config = try? String(contentsOf: folder.appendingPathComponent(".git/config"), encoding: .utf8) else { return [] }
        return config.split(separator: "\n").compactMap { line in
            let line = line.trimmingCharacters(in: .whitespaces)
            guard line.hasPrefix("url = ") else { return nil }
            return Project.repository(fromRemote: String(line.dropFirst(6)))
        }
    }

    /// False for a name the dictionary knows, such as "loop": seeing the word proves nothing.
    static func isDistinctive(_ name: String) -> Bool {
        if name.contains(".") || name.contains("-") { return true }
        let checker = NSSpellChecker.shared
        return checker.checkSpelling(
            of: name, startingAt: 0, language: "en", wrap: false, inSpellDocumentWithTag: 0, wordCount: nil
        ).location != NSNotFound
    }
}
