import Darwin
import Foundation
import SnaparioCore

/// The terminal tabs open in an app, read from the system. Every terminal, and every editor
/// with a terminal in it, gives a tab a device of its own, and the system keeps when that was
/// last typed into and printed to. So this knows no app by name.
nonisolated enum OpenTabs {
    static func of(_ app: pid_t) -> [TerminalTab] {
        var ids = [pid_t](repeating: 0, count: 16384)
        let count = proc_listallpids(&ids, Int32(ids.count * MemoryLayout<pid_t>.size))
        let processes = ids.prefix(Int(max(count, 0))).reduce(into: [pid_t: proc_bsdinfo]()) { all, id in
            var info = proc_bsdinfo()
            if proc_pidinfo(id, PROC_PIDTBSDINFO, 0, &info, Int32(MemoryLayout<proc_bsdinfo>.size)) > 0 { all[id] = info }
        }
        return processes.compactMap { id, info in
            // The program in front in its tab, which is the one that shows.
            guard info.e_tpgid == UInt32(id), responsible(for: id) == app,
                  let device = devname(dev_t(bitPattern: info.e_tdev), S_IFCHR).map({ "/dev/" + String(cString: $0) })
            else { return nil }
            let name = text(info.pbi_comm)
            // These show tabs of their own, which are listed as well.
            if ["tmux", "screen", "zellij"].contains(name) { return nil }
            var times = stat()
            guard stat(device, &times) == 0 else { return nil }
            let lastInput = date(times.st_atimespec)
            // An agent runs commands in terminals of its own that nobody sees. Nothing is typed
            // into those, so they are no tabs.
            let first = processes[getsid(id)] ?? info
            guard lastInput.timeIntervalSince1970 > Double(first.pbi_start_tvsec) + 2 else { return nil }
            // What was started in a tab by another program there, as a shell starts an
            // editor. The shell itself was started by the terminal.
            let started = processes[pid_t(info.pbi_ppid)].map { $0.e_tdev == info.e_tdev && text($0.pbi_comm) != "login" } ?? false
            return TerminalTab(
                folder: ["ssh", "mosh-client"].contains(name) ? nil : folder(of: id),
                lastInput: lastInput, lastOutput: date(times.st_mtimespec),
                hearsFocus: started && readsKeys(device))
        }
    }

    /// The app a process answers to. A terminal may run its tabs from a helper that is not its
    /// child, so the parents do not always lead there. This is how macOS itself decides whose
    /// permissions a process uses. Should it ever go away, no tab is found.
    private static func responsible(for id: pid_t) -> pid_t {
        typealias Ask = @convention(c) (pid_t) -> pid_t
        let anyImage = UnsafeMutableRawPointer(bitPattern: -2)
        guard let ask = dlsym(anyImage, "responsibility_get_pid_responsible_for_pid") else { return -1 }
        return unsafeBitCast(ask, to: Ask.self)(id)
    }

    private static func folder(of id: pid_t) -> String? {
        var paths = proc_vnodepathinfo()
        guard proc_pidinfo(id, PROC_PIDVNODEPATHINFO, 0, &paths, Int32(MemoryLayout<proc_vnodepathinfo>.size)) > 0 else { return nil }
        let path = text(paths.pvi_cdir.vip_path)
        return path.isEmpty ? nil : path
    }

    /// True while the program takes each key as it is pressed, as one that fills its tab does.
    private static func readsKeys(_ device: String) -> Bool {
        let file = open(device, O_RDONLY | O_NOCTTY | O_NONBLOCK)
        guard file >= 0 else { return false }
        defer { close(file) }
        var settings = termios()
        return tcgetattr(file, &settings) == 0 && settings.c_lflag & tcflag_t(ICANON) == 0
    }

    private static func date(_ time: timespec) -> Date {
        Date(timeIntervalSince1970: Double(time.tv_sec) + Double(time.tv_nsec) / 1e9)
    }

    /// A C string held in a tuple.
    private static func text<T>(_ characters: T) -> String {
        withUnsafeBytes(of: characters) { String(decoding: $0.prefix { $0 != 0 }, as: UTF8.self) }
    }
}
