import CoreML
import CryptoKit
import SnaparioCore

/// Runs the network that paints over what is erased in a photo: LaMa by Samsung Research, on this Mac only.
/// `Erase.mlpackage` is made from the published one by `Tools/make-erase-model.py`.
nonisolated enum ErasePainter {
    // Loading takes half a second, once. A model may be used from several threads.
    private nonisolated(unsafe) static let model: MLModel? = {
        guard let url = Bundle.main.url(forResource: "Erase", withExtension: "mlmodelc") else { return nil }
        let options = MLModelConfiguration()
        // Never on the graphics chip: Metal ends the whole app over this network.
        options.computeUnits = .cpuOnly
        return try? MLModel(contentsOf: url, configuration: options)
    }()

    /// What it painted last. Each part that is hidden draws all the others again, and those are the same.
    private nonisolated(unsafe) static let painted: NSCache<NSData, Painted> = {
        let cache = NSCache<NSData, Painted>()
        cache.countLimit = 8
        return cache
    }()
    private final class Painted: Sendable {
        let picture: [Float]
        init(_ picture: [Float]) { self.picture = picture }
    }

    /// Loads it ahead of the first part to go.
    static func warmUp() { Task.detached(priority: .utility) { _ = model } }

    /// Nil when it cannot be run, and then the part is filled with pieces of the photo.
    static let paint: PhotoFill.Painter = { input in
        let side = PhotoFill.side, key = NSData(data: Data(input.withUnsafeBytes { SHA256.hash(data: $0) }))
        if let known = painted.object(forKey: key) { return known.picture }
        guard let model, let array = try? MLMultiArray(shape: [1, 4, side as NSNumber, side as NSNumber], dataType: .float32) else { return nil }
        array.withUnsafeMutableBufferPointer(ofType: Float.self) { to, _ in _ = to.update(fromContentsOf: input) }
        guard let given = try? MLDictionaryFeatureProvider(dictionary: ["x": array]),
              let made = try? model.prediction(from: given).featureValue(for: "y")?.multiArrayValue else { return nil }
        let picture = MLShapedArray<Float>(converting: made).scalars
        painted.setObject(Painted(picture), forKey: key)
        return picture
    }
}
