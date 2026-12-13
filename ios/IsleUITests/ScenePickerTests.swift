import XCTest
import UIKit

final class ScenePickerTests: XCTestCase {
    @MainActor
    func testPickerLeavesSkyUnchanged() throws {
        continueAfterFailure = false
        let app = XCUIApplication()
        app.launchArguments = ["--preview-coast", "-coast", "2", "-still", "YES"]
        app.launch()
        let picker = app.buttons["scene-picker"]
        let blue = app.buttons["scene-Blue"]
        XCTAssertTrue(picker.waitForExistence(timeout: 60))
        XCTAssertEqual(picker.value as? String, "晴空海岸")

        func capture(_ name: String) -> UIImage {
            let screen = XCUIScreen.main.screenshot()
            let attachment = XCTAttachment(screenshot: screen)
            attachment.name = name
            attachment.lifetime = .keepAlways
            add(attachment)
            return screen.image
        }

        func checkClosed() {
            let closed = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: blue)
            wait(for: [closed], timeout: 10)
            XCTAssertTrue(picker.waitForExistence(timeout: 10))
            XCTAssertEqual(picker.value as? String, "晴空海岸")
        }

        // Compare the control and its surrounding sky, excluding the status bar.
        // Include a margin because the regression extended past the button frame.
        let area = picker.frame.insetBy(dx: -12, dy: -8)
        let initial = try pixels(capture("01-before"), in: area)
        func checkSky(_ name: String) throws {
            let after = try pixels(capture(name), in: area)
            XCTAssertEqual(initial.count, after.count)
            let total = zip(initial, after).reduce(0) { sum, pair in
                sum + abs(Int(pair.0) - Int(pair.1))
            }
            let delta = Double(total) / Double(initial.count)
            print("Sky difference \(name) = \(delta)")
            XCTAssertLessThan(delta, 1.0, "The closed picker changed the sky behind the button.")
        }

        picker.tap()
        XCTAssertTrue(blue.waitForExistence(timeout: 10))
        _ = capture("02-open")
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.15, dy: 0.40)).tap()
        checkClosed()
        try checkSky("03-dismissed")

        picker.tap()
        app.buttons["scene-Polar"].tap()
        XCTAssertTrue(picker.waitForExistence(timeout: 10))
        XCTAssertEqual(picker.value as? String, "极光之夜")
        picker.tap()
        blue.tap()
        checkClosed()
        try checkSky("04-reselected")

        picker.tap()
        XCTAssertTrue(blue.waitForExistence(timeout: 10))
        XCUIDevice.shared.press(.home)
        XCTAssertTrue(app.wait(for: .runningBackground, timeout: 15) || app.state == .runningBackgroundSuspended)
        app.activate()
        checkClosed()
        try checkSky("05-resumed")
    }

    private func pixels(_ image: UIImage, in area: CGRect) throws -> [UInt8] {
        let scale = image.scale
        let region = area.applying(CGAffineTransform(scaleX: scale, y: scale)).integral
        let crop = try XCTUnwrap(image.cgImage?.cropping(to: region))
        var bytes = [UInt8](repeating: 0, count: 4 * crop.width * crop.height)
        try bytes.withUnsafeMutableBytes { buffer in
            let ctx = try XCTUnwrap(CGContext(data: buffer.baseAddress, width: crop.width, height: crop.height,
                                              bitsPerComponent: 8, bytesPerRow: crop.width * 4,
                                              space: CGColorSpaceCreateDeviceRGB(),
                                              bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue))
            ctx.draw(crop, in: CGRect(x: 0, y: 0, width: crop.width, height: crop.height))
        }
        return bytes
    }
}
