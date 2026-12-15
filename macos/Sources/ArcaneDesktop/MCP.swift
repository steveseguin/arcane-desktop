import Foundation
import Darwin

// Run the installed binary with --arcane-mcp. A user-private Unix socket
// connects this adapter to the open SwiftUI window. No TCP port is opened.
enum MacTools {
    static let names = [
        "get_capabilities":"Show granted permissions and model features.",
        "get_status":"Check selected model and activity.",
        "list_models":"Show the model IDs discovered at connection.",
        "generate":"Ask the selected server a question outside the current conversation.",
        "cancel":"Cancel the current MCP inference request.",
        "get_chat":"Read visible chat text. Excludes images and reasoning.",
        "get_draft":"Read the current unsent message.",
        "set_draft":"Put text into an empty draft for review.",
        "attach_image":"Attach a supplied JPEG or PNG to the draft for review.",
        "send_message":"Send a new question in the open conversation if the draft is empty.",
        "list_voices":"List available system speech voices.",
        "speak":"Read text aloud with the Mac system voice.",
        "set_companion":"Keep the conversation above other apps or unpin it."
    ]
    static let workspace = ["get_chat","get_draft","send_message"]
    static let control = ["set_draft","attach_image","send_message","speak","set_companion"]
    static let inference = ["send_message","generate"]
    static let arguments = ["generate":"prompt","send_message":"prompt","set_draft":"text","speak":"text",
                            "set_companion":"enabled","attach_image":"image"]
    static func spec(_ key:String) -> Object {
        var properties=Object()
        if let arg=arguments[key] {
            if arg=="enabled" { properties[arg]=["type":"boolean"] }
            else { properties[arg]=["type":"string","minLength":1,"maxLength":arg=="image" ? 3_000_000 : 32768] as Object }
        }
        let schema:Object=["type":"object","properties":properties,"required":Array(properties.keys),"additionalProperties":false]
        return ["name":"arcane_"+key,"description":names[key]!, "inputSchema":schema,
                "annotations":["readOnlyHint":!control.contains(key) && key != "cancel","openWorldHint":inference.contains(key)]]
    }
    static func validate(_ params:Object) throws -> (String,Object) {
        guard let name=params["name"] as? String,name.hasPrefix("arcane_") else {throw Problem("Unknown tool.")}
        let key=String(name.dropFirst(7))
        guard names[key] != nil,let args=(params["arguments"] ?? Object()) as? Object else {throw Problem("Invalid tool call.")}
        if let arg=arguments[key] {
            guard args.count==1 else {throw Problem("Expected one argument.")}
            if arg=="enabled" {
                guard let n=args[arg] as? NSNumber,CFGetTypeID(n)==CFBooleanGetTypeID() else {throw Problem("Expected enabled.")}
            } else {
                guard let value=args[arg] as? String,!value.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty,
                      value.utf8.count <= (arg=="image" ? 3_000_000 : 32768) else {throw Problem("Missing or oversized "+arg+".")}
            }
        } else if !args.isEmpty { throw Problem("Unexpected arguments.") }
        return (key,args)
    }
    static func result(_ data:Object,failed:Bool=false) -> Object {
        let text=String(decoding:encode(data),as:UTF8.self)
        return ["content":[["type":"text","text":text]],"structuredContent":data,"isError":failed]
    }
    static func encode(_ value:Object) -> Data {
        (try? JSONSerialization.data(withJSONObject:value,options:[.withoutEscapingSlashes])) ?? Data("{}".utf8)
    }
    static func setup(_ path:String) -> String {
        String(decoding:encode(["mcpServers":["arcane":["command":path,"args":["--arcane-mcp"]] as Object]]),as:UTF8.self)
    }
}

private enum Channel {
    static let path=NSTemporaryDirectory()+"arcane-desktop-mcp.sock"
    static func open(_ listen:Bool,at path:String=path) throws -> Int32 {
        let fd=socket(AF_UNIX,SOCK_STREAM,0)
        guard fd>=0 else { throw Problem("Cannot open MCP connection.") }
        var addr=sockaddr_un()
        addr.sun_family=sa_family_t(AF_UNIX)
        addr.sun_len=UInt8(MemoryLayout<sockaddr_un>.size)
        let bytes=path.utf8CString
        guard bytes.count<=MemoryLayout.size(ofValue:addr.sun_path) else { close(fd);throw Problem("Socket path too long.") }
        withUnsafeMutableBytes(of:&addr.sun_path) { $0.copyBytes(from:bytes.map {UInt8(bitPattern:$0)}) }
        let rc=withUnsafePointer(to:&addr) { ptr in
            ptr.withMemoryRebound(to:sockaddr.self,capacity:1) { socketAddress in
                let size=socklen_t(MemoryLayout<sockaddr_un>.size)
                return listen ? Darwin.bind(fd,socketAddress,size) : Darwin.connect(fd,socketAddress,size)
            }
        }
        guard rc==0 else { close(fd);throw Problem("Enable MCP in the running Arcane app. Only one window can host it.") }
        return fd
    }
    static func configure(_ fd:Int32,seconds:Int) {
        var one:Int32=1
        var timeout=timeval(tv_sec:seconds,tv_usec:0)
        setsockopt(fd,SOL_SOCKET,SO_NOSIGPIPE,&one,socklen_t(MemoryLayout<Int32>.size))
        setsockopt(fd,SOL_SOCKET,SO_RCVTIMEO,&timeout,socklen_t(MemoryLayout<timeval>.size))
        setsockopt(fd,SOL_SOCKET,SO_SNDTIMEO,&timeout,socklen_t(MemoryLayout<timeval>.size))
    }
    static func write(_ fd:Int32,_ body:Object) throws {
        let data=MacTools.encode(body)
        guard data.count<=4_194_304 else { throw Problem("Reply too large.") }
        try data.withUnsafeBytes { buffer in
            var offset=0
            while offset<data.count {
                let n=Darwin.write(fd,buffer.baseAddress!.advanced(by:offset),data.count-offset)
                guard n>0 else { throw Problem("Client closed.") }
                offset+=n
            }
        }
        shutdown(fd,SHUT_WR)
    }
    static func read(_ fd:Int32) throws -> Object {
        var data=Data(), buffer=[UInt8](repeating:0,count:8192)
        while true {
            let n=Darwin.read(fd,&buffer,8192)
            if n==0 {break}
            guard n>0, data.count+n<=4_194_304 else {throw Problem("Incomplete MCP request or response.")}
            data.append(contentsOf:buffer.prefix(n))
        }
        guard let value=try JSONSerialization.jsonObject(with:data) as? Object else {throw Problem("Invalid request.")}
        return value
    }
}

final class MacLink {
    private let source:DispatchSourceRead
    private let path:String
    private let queue=DispatchQueue(label:"arcane.desktop.mcp")
    private var stopped=false
    typealias Handler = @MainActor (String,Object) async throws -> Object

    init(path:String?=nil,handler:@escaping Handler) throws {
        let file=path ?? Channel.path
        self.path=file
        if FileManager.default.fileExists(atPath:file) {
            if let test=try? Channel.open(false,at:file) { close(test);throw Problem("MCP is already running.") }
            var attr=stat()
            if lstat(file,&attr)==0 && attr.st_uid==getuid() && (attr.st_mode & S_IFMT)==S_IFSOCK { unlink(file) }
        }
        let fd=try Channel.open(true,at:file)
        guard chmod(file,0o600)==0,listen(fd,5)==0,fcntl(fd,F_SETFL,O_NONBLOCK)==0 else {
            close(fd);unlink(file);throw Problem("Cannot start the MCP connection.")
        }
        source=DispatchSource.makeReadSource(fileDescriptor:fd,queue:queue)
        source.setCancelHandler { close(fd) }
        source.setEventHandler { [weak self] in
            let client=accept(fd,nil,nil)
            guard client>=0 else {return}
            DispatchQueue.global().async { [weak self] in
                _=fcntl(client,F_SETFL,0)
                Channel.configure(client,seconds:8)
                guard let params=try? Channel.read(client) else {close(client);return}
                Task { @MainActor [weak self] in
                    let result:Object
                    do {
                        guard let self,!self.stopped else {throw Problem("MCP is off.")}
                        let (name,args)=try MacTools.validate(params)
                        let data=try await handler(name,args)
                        guard !self.stopped else {throw Problem("MCP is off.")}
                        result=MacTools.result(data)
                    } catch {
                        result=MacTools.result(["message":(error as? Problem)?.errorDescription ?? "Request interrupted or unavailable."],failed:true)
                    }
                    DispatchQueue.global().async { try? Channel.write(client,result); close(client) }
                }
            }
        }
        source.resume()
    }
    func stop() {
        if !stopped { stopped=true; source.cancel();unlink(path) }
    }
    deinit { stop() }

    static func call(_ params:Object,path:String?=nil) throws -> Object {
        let fd=try Channel.open(false,at:path ?? Channel.path)
        defer { close(fd) }
        Channel.configure(fd,seconds:180)
        try Channel.write(fd,params)
        return try Channel.read(fd)
    }
}

enum MacAdapter {
    static func run() {
        let output=NSLock()
        var ready=false
        func send(_ id:Any,_ result:Object,code:Int?=nil) {
            var reply:Object=["id":id,"jsonrpc":"2.0"]
            if let code {reply["error"]=["code":code,"message":"Invalid MCP request."] as Object}
            else {reply["result"]=result}
            output.lock()
            FileHandle.standardOutput.write(MacTools.encode(reply)+Data([10]))
            output.unlock()
        }
        while let line=readLine() {
            guard line.utf8.count<=4_194_304,let message=(try? JSONSerialization.jsonObject(with:Data(line.utf8))) as? Object else {
                send(NSNull(),[:],code:-32700);continue
            }
            guard let id=message["id"] else {continue}
            guard message["jsonrpc"] as? String=="2.0",let method=message["method"] as? String else {send(id,[:],code:-32600);continue}
            let params=message["params"] as? Object ?? [:]
            if method=="initialize" {
                ready=true
                let version=params["protocolVersion"] as? String ?? ""
                send(id,["protocolVersion":["2025-03-26","2025-06-18"].contains(version) ? version:"2025-11-25",
                         "capabilities":["tools":["listChanged":false]],"serverInfo":["name":"arcane-desktop","version":"0.1.0"]])
            } else if method=="ping" {send(id,[:])}
            else if !ready {send(id,[:],code:-32600)}
            else if method=="tools/list" {send(id,["tools":MacTools.names.keys.sorted().map(MacTools.spec)])}
            else if method=="tools/call" {
                guard (try? MacTools.validate(params)) != nil else {send(id,[:],code:-32602);continue}
                DispatchQueue.global().async {
                    do {send(id,try MacLink.call(params))}
                    catch {send(id,MacTools.result(["message":"Open Arcane and enable MCP. Check state before retrying."],failed:true))}
                }
            } else {send(id,[:],code:-32601)}
        }
    }
}
