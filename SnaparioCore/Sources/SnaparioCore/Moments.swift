/// Which stills of a recording are worth showing.
public enum Moments {
    /// From `count` samples: the first, each that differs from the one chosen last, and the
    /// last. More than `most` are thinned evenly, keeping both ends.
    public static func worthShowing(count: Int, most: Int, differs: (_ chosen: Int, _ sample: Int) -> Bool) -> [Int] {
        guard count > 0, most > 0 else { return [] }
        var chosen = [0]
        for sample in 1..<max(count, 1) where differs(chosen[chosen.count - 1], sample) {
            chosen.append(sample)
        }
        // How it ended matters even when little changed on the way there.
        if chosen.last != count - 1 { chosen.append(count - 1) }
        guard chosen.count > most else { return chosen }
        guard most > 1 else { return [chosen[0]] }
        return (0..<most).map { chosen[$0 * (chosen.count - 1) / (most - 1)] }
    }
}
