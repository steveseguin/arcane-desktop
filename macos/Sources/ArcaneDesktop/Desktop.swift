import SwiftUI
import UniformTypeIdentifiers
import AVFoundation

@main
enum Entry {
    @MainActor static func main() {
        if CommandLine.arguments.dropFirst().first=="--arcane-mcp" { MacAdapter.run(); return }
        Desktop.main()
    }
}

struct Desktop: App {
    var body: some Scene {
        Window("Arcane", id:"chat") {
            Conversation().frame(minWidth:390,minHeight:390)
        }.defaultSize(width:620,height:660)
    }
}

struct Conversation: View {
    @StateObject private var voice = Voice()
    @State private var address = "http://127.0.0.1:8001"
    @State private var key = ""
    @State private var compatible = false
    @State private var vision = false
    @State private var server: Server?
    @State private var model: Model?
    @State private var choices = [String]()
    @State private var selected = ""
    @State private var draft = ""
    @State private var photo: Data?
    @State private var history = [Message]()
    @State private var pinned = false
    @State private var read = false
    @State private var confirmTalk = false
    @State private var talking = false
    @State private var issue = ""
    @State private var job: Task<Void, Never>?
    @State private var active = UUID()
    @State private var disconnect = false
    @State private var pairing = false
    @State private var window: NSWindow?
    @State private var link: MacLink?
    @State private var shareWorkspace=false
    @State private var allowChanges=false
    @State private var allowInference=false
    @State private var mcpJob:Task<String,Error>?
    private var busy:Bool { job != nil || mcpJob != nil }

    var body: some View {
        VStack(alignment:.leading,spacing:12) {
            HStack {
                Label("Arcane",systemImage:"waveform.circle.fill").font(.title2.bold()).foregroundStyle(.indigo)
                if let model { Text(model.name).lineLimit(1).truncationMode(.middle) }
                Spacer()
                mcpMenu
                Button { pinned.toggle(); window?.level = pinned ? .floating : .normal }
                    label: { Image(systemName:pinned ? "pin.fill":"pin") }.help("Keep above other apps")
                if server != nil { Button("Disconnect") { disconnect = true } }
            }
            if server == nil { setup }
            else {
                Divider()
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment:.leading,spacing:18) {
                            if history.isEmpty { Text("What would you like to do?").font(.title2).padding(.vertical) }
                            ForEach(history) { item in
                                VStack(alignment:.leading,spacing:5) {
                                    Text(item.role=="user" ? "You":"Arcane").font(.headline)
                                    if let data = item.photo, let image=NSImage(data:data) {
                                        Image(nsImage:image).resizable().scaledToFit().frame(height:85)
                                    }
                                    Text(item.text.isEmpty ? "Thinking…":item.text).textSelection(.enabled)
                                    if item.interrupted { Text("Stopped").foregroundStyle(.secondary) }
                                    if item.role == "assistant" && !item.text.isEmpty && !busy && !voice.listening {
                                        Button("Read aloud") { voice.stop(); voice.say(item.text,done:true) }
                                    }
                                }.frame(maxWidth:.infinity,alignment:.leading).id(item.id)
                            }
                        }
                    }.onChange(of:history.last?.text) { _,_ in if let id=history.last?.id { proxy.scrollTo(id,anchor:.bottom) } }
                }
                if let data=photo, let image=NSImage(data:data) {
                    HStack {
                        Image(nsImage:image).resizable().scaledToFit().frame(height:66)
                        Button("Remove photo") { photo=nil }
                    }
                }
                TextField("Message Arcane…",text:editableDraft,axis:.vertical).lineLimit(1...6).textFieldStyle(.roundedBorder)
                    .onSubmit { send() }.disabled(busy)
                HStack {
                    Button { microphone() } label: { Image(systemName:voice.listening ? "mic.fill":"mic") }
                        .help("Dictate on this Mac").disabled(busy)
                    if model?.images == true {
                        Menu("Show") {
                            Button("Choose photo…") { pickPhoto() }
                            Button("Choose window…") { captureWindow() }
                        }.disabled(busy)
                    }
                    Toggle("Read replies",isOn:$read).disabled(talking).onChange(of:read) { _,on in if !on { voice.stop() } }
                    Spacer()
                    Button("Send") { send() }.keyboardShortcut(.return,modifiers:.command)
                        .disabled(busy || (draft.isEmpty && photo==nil)).buttonStyle(.borderedProminent)
                }
                Text(talking ? (voice.listening ? "Listening. Pause to send to "+address : "Voice chat · Microphone off") :
                        voice.listening ? "Listening on this Mac. Review before sending." :
                        "Send shares this chat and attached images with "+address).font(.caption).foregroundStyle(.secondary)
            }
            if !issue.isEmpty || !voice.error.isEmpty {
                Text(issue.isEmpty ? voice.error:issue).foregroundStyle(.secondary).textSelection(.enabled)
            }
            HStack {
                if busy { ProgressView().controlSize(.small) }
                if mcpJob != nil { Text("MCP request") }
                if server != nil && !talking {
                    Button("Voice chat") { confirmTalk=true }
                        .disabled(busy || !draft.isEmpty || voice.listening)
                }
                Spacer()
                Button("Stop") { stop() }.keyboardShortcut(.escape,modifiers:[])
            }
        }
        .padding(18).background(WindowReader { window=$0 })
        .sheet(isPresented:$pairing) { PairedComputers() }
        .onDisappear { stop(); link?.stop();link=nil }
        .confirmationDialog("Start voice chat?",isPresented:$confirmTalk) {
            Button("Start listening") { talk() }
        } message: {
            Text("Pause to send your words, this chat and attached images to " + address +
                 ". Speech recognition stays on this Mac. After each spoken reply the microphone opens again. Press Stop to finish.")
        }
        .onReceive(NotificationCenter.default.publisher(for:NSWindow.didMiniaturizeNotification)) { note in
            if note.object as? NSWindow === window { stop() }
        }
        .confirmationDialog("Disconnect and clear this chat and draft?",isPresented:$disconnect) {
            Button("Disconnect",role:.destructive) {
                stop(); server?.close(); server=nil; model=nil; choices=[]; key=""; draft=""; photo=nil; history=[]
            }
        }
    }

    @ViewBuilder private var setup: some View {
        Spacer()
        Text("Connect to Arcane").font(.title.bold())
        Text("Use your Arcane computer for inference and this Mac for speech.").foregroundStyle(.secondary)
        VStack(alignment:.leading) {
            TextField("Arcane server",text:$address).textFieldStyle(.roundedBorder).onChange(of:address) { _,_ in choices=[]; key="" }
            DisclosureGroup("Connection options") {
                VStack(alignment:.leading) {
                    SecureField("API key for this session, if needed",text:$key)
                    Toggle("Use another OpenAI-compatible endpoint",isOn:$compatible)
                        .onChange(of:compatible) { _,_ in choices=[]; key=""; vision=false }
                    if compatible { Toggle("The selected model accepts images",isOn:$vision) }
                }.padding(.top,6)
            }
            if !choices.isEmpty {
                Picker("Model",selection:$selected) { ForEach(choices,id:\.self) { id in Text(id).tag(id) } }
                if selected.hasSuffix("+ctx") { Text("This model can save notes on the server.") }
            }
            Button(choices.isEmpty ? "Find models":"Connect") { connect() }.buttonStyle(.borderedProminent)
        }.disabled(job != nil)
        Spacer()
    }

    private func stop() {
        active=UUID()
        mcpJob?.cancel()
        talking=false
        job?.cancel(); job=nil; voice.stop()
        if history.last?.role=="assistant" && history.last?.interrupted==true && history.last?.text=="" {
            history.removeLast()
            if let last=history.popLast() { draft=last.text; photo=last.photo }
        }
    }

    private func run(_ work:@escaping () async throws -> Void) {
        guard job==nil else { return }
        issue=""
        let id=UUID()
        active=id
        job=Task { @MainActor in
            guard active==id else { return }
            do { try await work() }
            catch {
                guard active==id else { return }
                issue=error.localizedDescription
                stop()
            }
            if active==id { job=nil }
        }
    }
    private func connect() {
        run {
            let host = try Server(address,compatible:compatible,key:key)
            do {
                if choices.isEmpty {
                    let ids = try await host.models()
                    try Task.checkCancellation()
                    choices=ids; selected=ids[0]
                    if ids.count>1 || selected.hasSuffix("+ctx") { host.close(); return }
                }
                let next = try await host.select(selected,allowImages:vision)
                try Task.checkCancellation()
                model=next; server=host
            } catch { host.close(); throw error }
        }
    }
    private var editableDraft: Binding<String> {
        Binding(get: { draft }, set: { text in
            // Voice chat intentionally controls its own auto-send draft.
            guard !talking, text != draft else { return }
            if voice.listening { voice.stop() }
            draft = text
        })
    }

    private func microphone() {
        if voice.listening { voice.stop(); return }
        let prefix=draft.isEmpty ? "" : draft+" "
        voice.beginManualDictation { draft=prefix+$0 }
    }
    private func pickPhoto() {
        let dialog=NSOpenPanel()
        dialog.allowedContentTypes=[.jpeg,.png]
        if dialog.runModal() == .OK, let url=dialog.url, let image=NSImage(contentsOf:url) {
            do { photo=try Photos.jpeg(image) } catch { issue=error.localizedDescription }
        }
    }
    private func captureWindow() {
        voice.stop()
        run {
            let picture=try await Photos.window()
            try Task.checkCancellation()
            if let picture { photo=picture }
        }
    }
    private func talk() {
        guard let model, let server, job==nil, draft.isEmpty else { return }
        talking=true
        run {
            while talking {
                try Task.checkCancellation()
                await voice.dictate { draft=$0 }
                try Task.checkCancellation()
                if !voice.error.isEmpty { talking=false; return }
                let clock=ContinuousClock()
                let start=clock.now
                var last=start, previous=""
                while voice.listening {
                    try await Task.sleep(for:.milliseconds(100))
                    if draft != previous { last=clock.now; previous=draft }
                    if !draft.isEmpty && last.duration(to:clock.now) >= .milliseconds(950) { break }
                    if draft.isEmpty && start.duration(to:clock.now) >= .seconds(15) { break }
                    if start.duration(to:clock.now) >= .seconds(45) { break }
                }
                try Task.checkCancellation()
                voice.stop()
                guard voice.error.isEmpty, !draft.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty else {
                    talking=false
                    if voice.error.isEmpty { issue="Voice chat paused. Start again when ready." }
                    return
                }
                try await answer(server,model,speak:true)
                try await Task.sleep(for:.milliseconds(200))
                while voice.player.isSpeaking { try await Task.sleep(for:.milliseconds(80)) }
            }
        }
    }
    private func send() {
        guard let model, let server, job==nil, !draft.isEmpty || photo != nil else { return }
        if voice.listening { voice.stop() }
        run { try await answer(server,model,speak:read) }
    }
    private func answer(_ server:Server,_ model:Model,speak:Bool) async throws {
        let images=history.compactMap(\.photo).reduce(0) { $0+$1.count } + (photo?.count ?? 0)
        guard images <= 32*1024*1024 else { throw Problem("Disconnect and start a fresh chat for more pictures.") }
        voice.stop()
        history.append(Message(role:"user",text:draft.isEmpty ? "Describe the image.":draft,photo:photo))
        draft=""; photo=nil
        let context=history
        history.append(Message(role:"assistant",text:"",interrupted:true))
        let index=history.count-1
        try await server.answer(context,model:model,voice:speak) { text in
            guard !Task.isCancelled, history.indices.contains(index) else { return }
            history[index].text=text
            if speak && (talking || read) { voice.say(text,done:false) }
        }
        try Task.checkCancellation()
        history[index].interrupted=false
        if speak && (talking || read) { voice.say(history[index].text,done:true) }
    }
}

extension Conversation {
    private var mcpMenu:some View {
        Menu(link==nil ? "Apps":"Apps · MCP on") {
            Button("Paired computers…") { voice.stop(); pairing=true }
                .disabled(busy || talking || voice.listening)
            Divider()
            Button(link==nil ? "Enable MCP for this session":"Turn off MCP") {
                if let link {
                    mcpJob?.cancel()
                    link.stop()
                    self.link=nil
                    shareWorkspace=false;allowChanges=false;allowInference=false
                } else {
                    do {link=try MacLink(handler:handleMcp)}
                    catch {issue=error.localizedDescription}
                }
            }
            Text("For trusted apps on this Mac")
            Group {
                Toggle("Share this chat and draft",isOn:$shareWorkspace)
                Toggle("Allow changes and playback",isOn:$allowChanges)
                Toggle("Allow inference on the connected server",isOn:$allowInference)
            }.disabled(link==nil || mcpJob != nil)
            Divider()
            Button("Copy MCP Setup") {
                guard let path=Bundle.main.executableURL?.path else {return}
                NSPasteboard.general.clearContents()
                NSPasteboard.general.setString(MacTools.setup(path),forType:.string)
            }
        }.fixedSize()
    }

    @MainActor private func handleMcp(_ name:String,_ args:Object) async throws -> Object {
        func permitted(_ key:String)->Bool {
            (!MacTools.workspace.contains(key) || shareWorkspace) &&
            (!MacTools.control.contains(key) || allowChanges) &&
            (!MacTools.inference.contains(key) || allowInference)
        }
        guard link != nil,permitted(name) else {throw Problem("Check the MCP permissions in Arcane.")}
        switch name {
        case "get_capabilities":
            return ["images":model?.images ?? false,"workspace":shareWorkspace,"control":allowChanges,
                    "connected_server_allowed":allowInference,
                    "permitted_tools":MacTools.names.keys.filter(permitted).sorted().map{"arcane_"+$0}]
        case "get_status":
            return ["model":model?.name ?? "","loaded":model != nil,"busy":busy,"mcp_busy":mcpJob != nil,"companion":pinned]
        case "cancel":
            mcpJob?.cancel()
            return ["requested":mcpJob != nil]
        case "list_models":return ["models":choices]
        case "list_voices":return ["voices":AVSpeechSynthesisVoice.speechVoices().map {["name":$0.name,"language":$0.language]}]
        default:break
        }
        guard !busy,!voice.listening,!disconnect,!confirmTalk else {throw Problem("Arcane is busy.")}
        let text=args["text"] as? String ?? ""
        let prompt=args["prompt"] as? String ?? ""
        switch name {
        case "set_companion":
            pinned=args["enabled"] as? Bool == true
            window?.level=pinned ? .floating:.normal
            return ["companion":pinned]
        case "speak":
            guard !voice.player.isSpeaking,!text.contains("```") else {throw Problem("Choose plain text and wait for playback.")}
            voice.stop();voice.say(text,done:true)
            return ["queued":true]
        default:break
        }
        guard let server,let model else {throw Problem("Connect to a model in Arcane first.")}
        switch name {
        case "get_chat":
            return ["total":history.count,"turns":history.suffix(30).map {["role":$0.role,"text":String($0.text.prefix(4096))]}]
        case "get_draft":return ["text":draft,"attached":photo != nil]
        case "set_draft":
            guard draft.isEmpty else {throw Problem("A draft is already open.")}
            draft=text
            return ["inserted":true]
        case "attach_image":
            guard model.images,photo==nil,let data=Data(base64Encoded:args["image"] as? String ?? ""),
                  let image=NSImage(data:data) else {throw Problem("Choose an image model and an empty attachment slot.")}
            photo=try Photos.jpeg(image)
            return ["attached":true]
        case "generate","send_message":
            if name=="send_message" && (!draft.isEmpty || photo != nil || voice.player.isSpeaking) {
                throw Problem("Finish the current draft or playback first.")
            }
            let task=Task<String,Error> { @MainActor in
                try Task.checkCancellation()
                if name=="send_message" {
                    draft=prompt
                    try await answer(server,model,speak:false)
                    return history.last?.text ?? ""
                }
                var visible=""
                try await server.answer([Message(role:"user",text:prompt)],model:model,voice:false) { visible=$0 }
                try Task.checkCancellation()
                return visible
            }
            mcpJob=task
            defer {mcpJob=nil}
            do {return ["text":try await task.value]}
            catch {
                if name=="send_message" { stop() }
                throw error
            }
        default:throw Problem("Unsupported tool.")
        }
    }
}

struct WindowReader: NSViewRepresentable {
    let ready: (NSWindow?) -> Void
    func makeNSView(context: Context) -> NSView {
        let view=NSView()
        DispatchQueue.main.async { ready(view.window) }
        return view
    }
    func updateNSView(_ nsView:NSView,context:Context) {}
}
