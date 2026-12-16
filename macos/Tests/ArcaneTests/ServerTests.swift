import XCTest
@testable import ArcaneDesktop

final class ServerTests: XCTestCase {
    func testPairedReview() throws {
        var job:Object=["job":"j","pair":"peer","prompt":"Question","status":"review","seq":0,
                        "incoming":true,"ended":false,"project":"p","digest":"digest"]
        func decode() throws -> Assignment {
            let view:Object=["jobs":[job],"pairs":[],"available":[],"applied":true]
            let data=try JSONSerialization.data(withJSONObject:view)
            return try XCTUnwrap(JSONDecoder().decode(PeerView.self,from:data).jobs.first)
        }
        let pending=try decode()
        XCTAssertFalse(pending.acceptsReply)
        XCTAssertNil(pending.action("accept")["text"])
        job["status"]="accepted"
        job["seq"]=1
        let accepted=try decode()
        XCTAssertTrue(accepted.acceptsReply)
        let reply=accepted.action("finish",text:"Answer")
        XCTAssertEqual(reply["text"] as? String,"Answer")
        XCTAssertEqual(reply["seq"] as? Int,1)
        XCTAssertEqual(reply["digest"] as? String,"digest")
        XCTAssertNil(reply["prompt"])
        job["ended"]=true
        XCTAssertFalse(try decode().acceptsReply)
    }
    func testMcp() async throws {
        let path=NSTemporaryDirectory()+"arcane-"+UUID().uuidString.prefix(8)+".sock"
        let link=try MacLink(path:path) { name,args in
            guard name=="get_status" else {throw Problem("Unsupported")}
            return ["busy":false]
        }
        defer {link.stop()}
        let response=try await Task.detached {
            try MacLink.call(["name":"arcane_get_status"],path:path)
        }.value
        XCTAssertEqual(response["isError"] as? Bool,false)
        let data=try XCTUnwrap(response["structuredContent"] as? Object)
        XCTAssertEqual(data["busy"] as? Bool,false)
        XCTAssertThrowsError(try MacTools.validate(["name":"arcane_get_draft","arguments":["unknown":1]]))
        XCTAssertThrowsError(try MacTools.validate(["name":"arcane_set_companion","arguments":["enabled":1]]))
        XCTAssertThrowsError(try MacTools.validate(["name":"arcane_generate"]))
        XCTAssertTrue(MacTools.setup("/Applications/Arcane.app/test").contains("--arcane-mcp"))
    }
    func testRoutes() throws {
        let host = try Server("http://127.0.0.1:8001", compatible:false)
        XCTAssertEqual(try host.request("health", selector:"camera+ctx").url?.query, "model=camera%2Bctx")
        XCTAssertThrowsError(try Server("http://example.org",compatible:false,key:"demo"))
        XCTAssertThrowsError(try Server("https://example.org/v1",compatible:false))
        let other = try Server("https://example.org/inference/v1/",compatible:true)
        XCTAssertEqual(try other.request("v1/models").url?.path,"/inference/v1/models")
    }
    func testReasoning() {
        for text in ["<th","<think>partial","<thinking>hmm</think","<THINK>hidden</think>"] {
            XCTAssertEqual(Server.visible(text),"")
        }
        XCTAssertEqual(Server.visible("<think>private</think>\nAnswer"),"Answer")
        XCTAssertEqual(Server.visible("Literal <think>"),"Literal <think>")
    }
    func testMedia() throws {
        let message=Message(role:"user",text:"Which color?",photo:Data([1,2,3]))
        let parts=try XCTUnwrap(message.payload["content"] as? [Object])
        XCTAssertEqual(parts.count,2)
        XCTAssertEqual(parts[0]["type"] as? String,"image_url")
    }
}
