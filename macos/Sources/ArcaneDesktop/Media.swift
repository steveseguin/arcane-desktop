import AppKit
import AVFoundation
import Speech

@MainActor
final class Voice: ObservableObject {
    let player = AVSpeechSynthesizer()
    private var read = 0
    private let engine = AVAudioEngine()
    private var recognition: SFSpeechRecognitionTask?
    private var capture: SFSpeechAudioBufferRecognitionRequest?
    private var epoch = UUID()
    @Published private(set) var listening = false
    @Published var error = ""

    func say(_ text: String, done: Bool) {
        guard text.count >= read else { return }
        let tail = text.dropFirst(read)
        var length = done ? tail.count : 0
        if !done, let stop = tail.lastIndex(where: { ".?!。？！\n".contains($0) }), tail.index(after: stop) < tail.endIndex {
            length = tail.distance(from: tail.startIndex, to: tail.index(after: stop))
        }
        guard length > 0 else { return }
        let phrase = String(tail.prefix(length)).trimmingCharacters(in:.whitespacesAndNewlines)
        read += length
        if !phrase.isEmpty && !text.contains("```") { player.speak(AVSpeechUtterance(string:phrase)) }
    }
    func stop() {
        epoch = UUID()
        player.stopSpeaking(at:.immediate)
        read = 0
        if capture != nil {
            engine.stop()
            engine.inputNode.removeTap(onBus:0)
            capture?.endAudio()
            capture = nil
        }
        recognition?.cancel()
        recognition = nil
        listening = false
    }

    private func prepareDictation() -> UUID {
        stop()
        error = ""
        listening = true
        return epoch
    }

    func beginManualDictation(update: @escaping (String) -> Void) {
        let id = prepareDictation()
        Task { [weak self] in
            guard let self, id == self.epoch else { return }
            await self.startDictation(id: id, update: update)
        }
    }

    func dictate(update: @escaping (String) -> Void) async {
        let id = prepareDictation()
        await startDictation(id: id, update: update)
    }

    private func startDictation(id: UUID, update: @escaping (String) -> Void) async {
        let permission = await withCheckedContinuation { continuation in
            SFSpeechRecognizer.requestAuthorization { continuation.resume(returning:$0) }
        }
        guard id == epoch else { return }
        guard permission == .authorized, await AVCaptureDevice.requestAccess(for:.audio),
              let recognizer = SFSpeechRecognizer(), recognizer.supportsOnDeviceRecognition && recognizer.isAvailable
        else {
            if id == epoch { stop(); error = "Allow microphone and speech access and install on-device dictation for your language." }
            return
        }
        guard id == epoch else { return }
        let request = SFSpeechAudioBufferRecognitionRequest()
        request.requiresOnDeviceRecognition = true
        request.shouldReportPartialResults = true
        let input = engine.inputNode
        let format = input.outputFormat(forBus:0)
        guard format.channelCount > 0 && format.sampleRate > 0 else { stop(); error = "Connect a microphone."; return }
        recognition = recognizer.recognitionTask(with:request) { [weak self] result, problem in
            Task { @MainActor in
                guard let self, id == self.epoch else { return }
                if let result { update(result.bestTranscription.formattedString) }
                if problem != nil { self.error="Dictation stopped. Review your draft before sending." }
                if problem != nil || result?.isFinal == true { self.stop() }
            }
        }
        capture = request
        input.installTap(onBus:0, bufferSize:1024, format:format) { buffer,_ in request.append(buffer) }
        do { try engine.start() } catch { stop(); self.error = error.localizedDescription }
    }
}

enum Photos {
    static func jpeg(_ image: NSImage) throws -> Data {
        let side = max(image.size.width,image.size.height)
        guard side>0 else { throw Problem("Empty photo.") }
        let scale = min(1,1280/side)
        let size = NSSize(width: image.size.width*scale, height:image.size.height*scale)
        let small = NSImage(size:size)
        small.lockFocus()
        image.draw(in:NSRect(origin:.zero,size:size))
        small.unlockFocus()
        guard let data = small.tiffRepresentation, let converted = NSBitmapImageRep(data:data)?.representation(using:.jpeg,properties:[.compressionFactor:0.85])
        else { throw Problem("Couldn’t prepare the image.") }
        return converted
    }

    // macOS supplies the picker. No recording or continuous capture.
    static func window() async throws -> Data? {
        let file = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString+".png")
        defer { try? FileManager.default.removeItem(at:file) }
        let task = Process()
        task.executableURL = URL(fileURLWithPath:"/usr/sbin/screencapture")
        task.arguments = ["-i","-w","-o",file.path]
        try task.run()
        while task.isRunning {
            if Task.isCancelled { task.terminate(); return nil }
            try? await Task.sleep(nanoseconds:50_000_000)
        }
        guard task.terminationStatus==0, let image = NSImage(contentsOf:file) else { return nil }
        return try jpeg(image)
    }
}
