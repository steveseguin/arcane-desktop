import XCTest
@testable import ArcaneDesktop

final class ServerTests: XCTestCase {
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
