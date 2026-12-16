import SwiftUI
import Foundation
import AppKit

struct Peer: Decodable, Identifiable {
    let id, peer, phase: String
    let code, model: String?
    let live, team, online, vision: Bool
}
struct Assignment: Decodable {
    let job, pair, prompt, status, project, digest: String
    let seq: Int
    let incoming, ended: Bool
    let result, role: String?
    var replyKey: String { pair+"/"+job }
    var acceptsReply: Bool { incoming && !ended && (status=="accepted" || status=="running") }
    func action(_ type:String, text:String?=nil) -> Object {
        var request:Object=["type":type,"pair":pair,"job":job,"seq":seq,"digest":digest,"project":project]
        if let text { request["text"]=text }
        return request
    }
}
struct PeerView: Decodable {
    let pairs: [Peer]
    let available: [String]
    let jobs: [Assignment]
    let warning: String?
    let applied: Bool
}

// The same helper and comparison transcript as Windows. A live turn owns
// its own pipe and cannot use a server credential or local chat history.
@MainActor final class PeerConnection: ObservableObject {
    @Published var snapshot: PeerView?
    @Published var error=""
    @Published var working=false
    @Published var partial=""
    private var input: FileHandle?

    func stop() { try? input?.close(); input=nil }

    func request(_ id:String, _ action:Object) async throws -> String {
        let child=Process(), pipe=Pipe(), output=Pipe()
        let paths=["/opt/homebrew/bin/node","/usr/local/bin/node","/opt/local/bin/node"]
        guard let node=paths.first(where:{FileManager.default.isExecutableFile(atPath:$0)}),
              let script=Bundle.main.url(forResource:"desktop",withExtension:"cjs")
        else { throw Problem("Install Node.js 22.19 or later and use the packaged Arcane app.") }
        child.executableURL=URL(fileURLWithPath:node)
        child.arguments=[script.path]
        child.standardInput=pipe
        child.standardOutput=output
        child.standardError=FileHandle.nullDevice
        try child.run()
        let handle=pipe.fileHandleForWriting
        input=handle
        defer {
            try? handle.close()
            if input === handle { input=nil }
        }
        var data=try JSONSerialization.data(withJSONObject:["self":id,"action":action] as Object)
        data.append(10)
        try handle.write(contentsOf:data)
        for try await line in output.fileHandleForReading.bytes.lines {
            guard let message=try JSONSerialization.jsonObject(with:Data(line.utf8)) as? Object else { break }
            if let part=message["part"] as? String { partial=part; continue }
            if let view=message["view"] as? Object {
                if let status=view["status"] as? String { return status }
                snapshot=try JSONDecoder().decode(PeerView.self,from:JSONSerialization.data(withJSONObject:view))
                return "updated"
            }
        }
        throw Problem("Check the Ninja installation, local ID and private room, then refresh.")
    }
}

struct PairedComputers: View {
    @Environment(\.dismiss) private var dismiss
    @StateObject private var client=PeerConnection()
    @StateObject private var voice=Voice()
    @AppStorage("ArcaneNinjaID") private var local="arcane"
    @State private var selected=""
    @State private var drafts=[String:String]()
    @State private var threads=[String:[Message]]()
    @State private var include=false
    @State private var read=false
    @State private var reviewer=""
    @State private var mode="live"
    @State private var removing:Peer?
    @State private var leaving=false
    private var target: Peer? { client.snapshot?.pairs.first { $0.id==selected && $0.phase=="paired" } }
    private var draft: Binding<String> {
        Binding(get:{drafts[selected] ?? ""},set:{drafts[selected]=$0})
    }
    private var history:[Message] { threads[selected] ?? [] }
    private var context:String {
        let complete=history.filter { !$0.interrupted }
        guard complete.count>=2, let reply=complete.last, reply.role=="assistant" else { return "" }
        return "Previous question: "+complete[complete.count-2].text+"\nPrevious answer: "+reply.text+"\nFollow-up: "
    }
    private var prompt:String { (include && mode=="live" ? context : "")+draft.wrappedValue }
    private func perform(_ action:Object, clearing replyKey:String?=nil) {
        if client.working { return }
        voice.stop()
        let key=selected, question=draft.wrappedValue
        let live=action["type"] as? String=="live"
        client.working=true
        client.error=""
        client.partial=""
        Task { @MainActor in
            defer { client.working=false; client.partial="" }
            do {
                let status=try await client.request(local,action)
                if live {
                    let ok=status=="done" && !client.partial.isEmpty
                    if !client.partial.isEmpty {
                        threads[key,default:[]].append(Message(role:"user",text:question,interrupted:!ok))
                        threads[key,default:[]].append(Message(role:"assistant",text:client.partial,interrupted:!ok))
                    }
                    if ok {
                        drafts[key]=""; include=false
                        if read { voice.say(client.partial,done:true) }
                    } else { client.error=status=="busy" ? "Worker busy. Try again later." : "No complete answer. Your draft is here." }
                } else if let view=client.snapshot {
                    client.error=view.warning ?? ""
                    if view.applied && action["text"] != nil { drafts[replyKey ?? key]="" }
                    if target==nil { select(view.pairs.first { $0.phase=="paired" }) }
                }
            } catch { client.error=error.localizedDescription }
        }
    }
    private func select(_ p:Peer?) {
        voice.stop()
        selected=p?.id ?? ""
        mode=p?.live==true ? "live":"send"
        reviewer=""; include=false
    }
    private var navigation: some View {
        VStack(alignment:.leading,spacing:10) {
            HStack {
                Text("Paired computers").font(.title2.bold())
                Spacer()
                if client.snapshot != nil { Button("Refresh") { perform(["type":"refresh"]) }.disabled(client.working) }
                Button("Done") {
                    if client.working || drafts.values.contains(where:{!$0.isEmpty}) { leaving=true }
                    else { dismiss() }
                }
            }
            if client.snapshot==nil {
                Text("Start Ninja in your private room. Enter this Mac’s local Ninja ID.")
                TextField("Ninja ID",text:$local).textFieldStyle(.roundedBorder).disabled(client.working)
                HStack {
                    Link("Setup guide",destination:URL(string:"https://github.com/steveseguin/arcane-desktop/blob/main/macos/README.md")!)
                    Spacer()
                    Button("Connect") { perform(["type":"refresh"]) }.disabled(client.working || local.isEmpty)
                }
            }
        }
    }
    @ViewBuilder private func connections(_ view:PeerView) -> some View {
        HStack {
            Menu(target?.peer ?? "Choose a computer") {
                ForEach(view.pairs.filter{$0.phase=="paired"}) { p in
                    Button(p.peer) { select(p) }
                }
            }
            Menu("Pair") {
                ForEach(view.available,id:\.self) { id in
                    Button("Invite "+id) { perform(["type":"invite","peer":id]) }
                }
                if let p=target { Button("Unpair "+p.peer,role:.destructive) { removing=p } }
            }
        }.disabled(client.working)
        ForEach(view.pairs.filter{$0.phase != "paired"}) { p in
            VStack(alignment:.leading) {
                Text(p.peer+" · "+(p.model ?? "Manual review")).bold()
                if let code=p.code {
                    Text(code).font(.title3.monospaced()).textSelection(.enabled)
                    Text("Compare all groups privately. Only confirm a match. Access lasts 30 days."+(p.live ? " Live chat." : "")+(p.team ? " Draft and review." : "")+(p.vision ? " Photos allowed." : ""))
                }
                HStack {
                    if p.phase=="invite" {
                        Button("Compare codes") { perform(["type":"compare","pair":p.id]) }
                    } else if p.phase=="compare", let code=p.code {
                        Button("Codes match") { perform(["type":"confirm","pair":p.id,"code":code]) }
                    } else {
                        Text("Waiting for confirmation. Refresh to check.")
                        if p.phase=="pending" {
                            Menu("Copy invite") {
                                Button("Saved requests") { copyInvite(p,"") }
                                Button("Also allow live chat") { copyInvite(p,"/live") }
                                Button("Also allow draft and review") { copyInvite(p,"/team") }
                                Button("Live chat and draft review") { copyInvite(p,"/both") }
                            }
                        }
                    }
                    Button("Cancel") { perform(["type":"remove","pair":p.id]) }
                }
            }.disabled(client.working)
        }
    }
    private func copyInvite(_ peer:Peer, _ mode:String) {
        let board=NSPasteboard.general
        board.clearContents()
        board.setString("arcane:pair/"+String(peer.id.prefix(12))+mode,forType:.string)
    }
    @ViewBuilder private func assignment(_ job:Assignment) -> some View {
        let key=job.replyKey
        let reply=Binding<String>(get:{drafts[key] ?? ""},set:{drafts[key]=$0})
        VStack(alignment:.leading,spacing:6) {
            Text((job.incoming ? "Received" : "Sent")+" · "+(job.status=="review" ? "Needs review":job.status)).font(.caption)
            Text(job.prompt).textSelection(.enabled)
            if let result=job.result, !result.isEmpty { Text(result).textSelection(.enabled) }
            if !job.ended && job.incoming && job.status=="review" {
                HStack {
                    Button("Decline") { perform(job.action("stop")) }
                    Button("Accept") { perform(job.action("accept")) }
                }
            } else if job.acceptsReply {
                TextField("Your reply",text:reply,axis:.vertical).lineLimit(2...5).textFieldStyle(.roundedBorder)
                HStack {
                    Text("\(reply.wrappedValue.utf16.count)/2000").font(.caption)
                    Button("Send reply") { perform(job.action("finish",text:reply.wrappedValue),clearing:key) }
                        .disabled(reply.wrappedValue.utf16.count>2000 ||
                            reply.wrappedValue.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty)
                }
            } else if let unsent=drafts[key], !unsent.isEmpty {
                Text("Unsent reply · "+unsent).textSelection(.enabled)
            } else if !job.ended && !job.incoming && job.status != "stopping" {
                Button("Request stop") { perform(job.action("stop")) }
            }
            Divider()
        }.disabled(client.working)
    }
    @ViewBuilder private func composer(_ peer:Peer, _ view:PeerView) -> some View {
        Text(peer.peer+" · "+(peer.model ?? "Manual reply")+(peer.online ? "":" · Offline")).font(.headline)
        HStack {
            Picker("Mode",selection:$mode) {
                Text("Ask for later").tag("send")
                if peer.live { Text("Live chat").tag("live") }
                if peer.team { Text("Draft and review").tag("team") }
            }.disabled(client.working)
            if mode=="team" {
                Picker("Reviewer",selection:$reviewer) {
                    Text("Choose…").tag("")
                    ForEach(view.pairs.filter{$0.id != peer.id && $0.phase=="paired" && $0.team}) { item in
                        Text(item.peer).tag(item.id)
                    }
                }.disabled(client.working)
            }
        }
        if mode=="live" {
            HStack {
                if !context.isEmpty { Toggle("Include last exchange",isOn:$include) }
                Toggle("Read replies",isOn:$read)
            }.disabled(client.working)
        }
        TextField("Message for "+peer.peer,text:draft,axis:.vertical).lineLimit(2...5)
            .textFieldStyle(.roundedBorder).disabled(client.working || voice.listening)
        HStack {
            Button(voice.listening ? "Stop dictation":"Dictate") {
                if voice.listening { voice.stop(); return }
                let start=draft.wrappedValue, key=selected
                Task { await voice.dictate { words in drafts[key]=start+words } }
            }.disabled(client.working)
            Text("\(prompt.utf16.count)/2000").foregroundStyle(.secondary)
            Spacer()
            Button("Stop") { voice.stop();client.stop() }
            Button("Send") { perform(["type":mode,"pair":peer.id,"text":prompt,"reviewer":reviewer]) }
                .buttonStyle(.borderedProminent)
                .disabled(client.working || voice.listening || prompt.utf16.count>2000 ||
                    draft.wrappedValue.trimmingCharacters(in:.whitespacesAndNewlines).isEmpty ||
                    (mode=="live" && !peer.online) || (mode=="team" && reviewer.isEmpty))
        }
    }
    var body:some View {
        VStack(alignment:.leading,spacing:12) {
            navigation
            if let view=client.snapshot {
                ScrollView {
                    VStack(alignment:.leading,spacing:10) {
                        connections(view)
                        if mode=="live" {
                            ForEach(history) { m in
                                Text(m.role=="user" ? "You":m.interrupted ? "Partial reply":"Arcane").bold()
                                Text(m.text).textSelection(.enabled)
                            }
                            if !client.partial.isEmpty { Text(client.partial).textSelection(.enabled) }
                        } else {
                            ForEach(view.jobs.filter{$0.pair==selected},id:\.job) { job in
                                assignment(job)
                            }
                        }
                    }.frame(maxWidth:.infinity,alignment:.leading)
                }
                if let p=target { composer(p,view) }
                Text("Only your selected text is shared. Live chats clear when you leave.").font(.caption)
            }
            if client.working { ProgressView().controlSize(.small) }
            if !client.error.isEmpty { Text(client.error) }
            if !voice.error.isEmpty { Text(voice.error) }
        }
        .frame(minWidth:500,minHeight:410).padding(20)
        .interactiveDismissDisabled()
        .onDisappear { voice.stop();client.stop() }
        .confirmationDialog("Stop and discard live chats and drafts?",isPresented:$leaving) {
            Button("Leave",role:.destructive) { client.stop();voice.stop();dismiss() }
        }
        .alert("Remove this pairing?",isPresented:Binding(get:{removing != nil},set:{if !$0 {removing=nil}}),presenting:removing) { peer in
            Button("Unpair",role:.destructive) { perform(["type":"remove","pair":peer.id]) }
            Button("Cancel",role:.cancel) {}
        }
    }
}
