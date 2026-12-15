import Foundation

typealias Object = [String: Any]

struct Problem: LocalizedError {
    let errorDescription: String?
    init(_ message: String) { errorDescription = message }
}

struct Message: Identifiable {
    let id = UUID()
    let role: String
    var text: String
    var photo: Data?
    var interrupted = false
    var payload: Object {
        guard let photo else { return ["role": role, "content": text] }
        let parts: [Object] = [
            ["type": "image_url", "image_url": ["url": "data:image/jpeg;base64," + photo.base64EncodedString()]],
            ["type": "text", "text": text]
        ]
        return ["role": role, "content": parts]
    }
}

struct Model {
    let name: String
    let images: Bool
    let thinking: Bool
}

// Keep an explicitly chosen compatible provider separate from Arcane discovery.
final class Server: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
    let root: URL
    let compatible: Bool
    private let key: String
    private lazy var session: URLSession = {
        let config = URLSessionConfiguration.ephemeral
        config.httpShouldSetCookies = false
        config.urlCache = nil
        config.timeoutIntervalForRequest = 90
        return URLSession(configuration: config, delegate: self, delegateQueue: nil)
    }()

    init(_ address: String, compatible: Bool, key: String = "") throws {
        guard let url = URL(string: address.trimmingCharacters(in: .whitespacesAndNewlines)),
              let host = url.host, !host.isEmpty, ["https","http"].contains(url.scheme),
              url.user == nil, url.password == nil, url.query == nil, url.fragment == nil,
              compatible || url.path.isEmpty || url.path == "/" else {
            throw Problem("Enter a server address. For Arcane use the root URL.")
        }
        if !key.isEmpty && url.scheme != "https" && !["localhost","127.0.0.1","[::1]"].contains(host) {
            throw Problem("Use HTTPS for a remote server with an API key.")
        }
        root = url
        self.compatible = compatible
        self.key = key
    }
    func close() { session.invalidateAndCancel() }
    func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                    newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        completionHandler(nil)
    }
    func request(_ path: String, selector: String? = nil) throws -> URLRequest {
        var base = root
        if compatible && !path.hasPrefix("health") && root.lastPathComponent == "v1" {
            base.deleteLastPathComponent()
        }
        guard var parts = URLComponents(url: base.appendingPathComponent(path), resolvingAgainstBaseURL: false)
        else { throw Problem("Invalid address.") }
        if let selector {
            parts.queryItems = [URLQueryItem(name: "model", value: selector)]
            parts.percentEncodedQuery = parts.percentEncodedQuery?.replacingOccurrences(of: "+", with: "%2B")
        }
        guard let url = parts.url else { throw Problem("Invalid address.") }
        var req = URLRequest(url: url)
        if !key.isEmpty { req.setValue("Bearer " + key, forHTTPHeaderField: "Authorization") }
        return req
    }
    func check(_ response: URLResponse) throws {
        guard let http = response as? HTTPURLResponse, (200...299).contains(http.statusCode) else {
            throw Problem("Server returned HTTP \((response as? HTTPURLResponse)?.statusCode ?? 0). Check the address, model and access.")
        }
    }
    func get(_ path: String, selector: String? = nil) async throws -> Object {
        let (data, response) = try await session.data(for: request(path, selector: selector))
        try check(response)
        guard data.count <= 4_194_304, let body = try JSONSerialization.jsonObject(with: data) as? Object
        else { throw Problem("Invalid server response.") }
        return body
    }
    func models() async throws -> [String] {
        let list = try await get("v1/models")
        let ids = ((list["data"] as? [Object]) ?? []).compactMap { $0["id"] as? String }.filter { !$0.isEmpty }
        guard !ids.isEmpty else { throw Problem("Load a model on the server first.") }
        return ids
    }
    func select(_ id: String, allowImages: Bool) async throws -> Model {
        if compatible { return Model(name:id, images:allowImages, thinking:false) }
        let (data, response) = try await session.data(for: request("health"))
        try check(response)
        guard var health = try JSONSerialization.jsonObject(with:data) as? Object else { throw Problem("Expected Arcane health.") }
        if (response as? HTTPURLResponse)?.value(forHTTPHeaderField: "X-B70-Slot") != nil {
            health = try await get("health", selector:id)
        }
        let client = health["client_capabilities"] as? Object
        let caps = client ?? health["capabilities"] as? Object
        guard let caps, client?["chat"] as? Bool != false, health["status"] as? String != "idle"
        else { throw Problem("This worker cannot chat. Check the loaded model.") }
        return Model(name:id, images:caps["vision"] as? Bool == true || (client == nil && health["vision_helper"] as? Bool == true),
                     thinking:caps["thinking_control"] as? Bool == true)
    }

    func answer(_ messages: [Message], model: Model, voice: Bool, receive: (String) async -> Void) async throws {
        var req = try request("v1/chat/completions")
        req.httpMethod = "POST"
        req.setValue("application/json", forHTTPHeaderField:"Content-Type")
        var body: Object = ["model":model.name, "messages":messages.map(\.payload), "stream":true, "max_tokens":voice ? 160 : 768]
        if voice {
            let guide=Message(role:"system",text:"Speak naturally. Keep answers short unless asked for detail.")
            body["messages"] = ([guide]+messages).map(\.payload)
            if model.thinking { body["enable_thinking"] = false }
        }
        req.httpBody = try JSONSerialization.data(withJSONObject:body)
        let (bytes, response) = try await session.bytes(for:req)
        try check(response)
        var raw = "", finished = false, display = ""
        for try await line in bytes.lines {
            try Task.checkCancellation()
            guard line.hasPrefix("data:") else { continue }
            let json = line.dropFirst(5).trimmingCharacters(in:.whitespaces)
            if json == "[DONE]" { finished = true; break }
            guard let item = try JSONSerialization.jsonObject(with:Data(json.utf8)) as? Object,
                  item["error"] == nil else { throw Problem("The server stopped this answer.") }
            guard let choice = (item["choices"] as? [Object])?.first else { continue }
            if choice["finish_reason"] as? String == "length" { throw Problem("Reply limit reached.") }
            guard let part = (choice["delta"] as? Object)?["content"] as? String else { continue }
            raw += part
            guard raw.utf8.count < 1_048_576 else { throw Problem("Reply is too long.") }
            let next = Self.visible(raw)
            if next != display { display = next; await receive(display) }
        }
        guard finished && !display.isEmpty else { throw Problem("No complete visible reply. Check the model or connection.") }
    }

    static func visible(_ raw: String) -> String {
        var text = raw.drop(while: { $0.isWhitespace })
        while !text.isEmpty {
            let tags = ["<think>", "<thinking>"]
            if tags.contains(where: { $0.hasPrefix(text.lowercased()) }) { return "" }
            guard let tag = tags.first(where: { text.prefix($0.count).lowercased() == $0 }) else { break }
            guard let closing = text.range(of:"</" + tag.dropFirst(), options:.caseInsensitive) else { return "" }
            text = text[closing.upperBound...].drop(while: { $0.isWhitespace })
        }
        return String(text)
    }
}
