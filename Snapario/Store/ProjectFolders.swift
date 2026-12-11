import AppKit
import SnaparioCore

/// The projects there are to sort captures into: the folders in ~/Dev.
enum ProjectFolders {
    static let root: URL = {
        #if DEBUG
        // The click-through check keeps to itself.
        if SelfCheck.isOn { return SelfCheck.folder.appendingPathComponent("Projects", isDirectory: true) }
        // SNAPARIO_PROJECTS=<folder> looks for projects somewhere else, for scripted checks.
        if let other = ProcessInfo.processInfo.environment["SNAPARIO_PROJECTS"] {
            return URL(fileURLWithPath: other, isDirectory: true)
        }
        #endif
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Dev", isDirectory: true)
    }()

    /// Read anew each time, so a folder made a minute ago is already a project.
    static func all() -> [Project] {
        folders(in: root).compactMap { folder in
            let name = folder.lastPathComponent
            // Where old and unfinished things go, which no capture is "from".
            guard name != "archive", !name.hasPrefix("untitled") else { return nil }
            // A project's repositories may sit one level down, as a frontend and a backend do.
            let repositories = ([folder] + folders(in: folder)).flatMap(remotes)
            return Project(name: name, repositories: repositories, distinctive: isDistinctive(name))
        }
    }

    private static func folders(in folder: URL) -> [URL] {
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
    private static func isDistinctive(_ name: String) -> Bool {
        if name.contains(".") || name.contains("-") { return true }
        let checker = NSSpellChecker.shared
        return checker.checkSpelling(
            of: name, startingAt: 0, language: "en", wrap: false, inSpellDocumentWithTag: 0, wordCount: nil
        ).location != NSNotFound
    }
}
