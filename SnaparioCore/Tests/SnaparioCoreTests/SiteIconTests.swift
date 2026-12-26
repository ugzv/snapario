import Foundation
import Testing
@testable import SnaparioCore

/// Failure: a shared picture shows a stretched, blurry site icon though the site offers a sharp one.
@Test func aSharpIconComesBeforeASmallOne() throws {
    let page = try #require(URL(string: "https://example.com/"))
    let html = """
        <link rel="stylesheet" href="/style.css"><link rel="mask-icon" href="/mask.svg">
        <link rel="icon" href="http://example.com/open.png" sizes="512x512">
        <link rel="icon" sizes="16x16 32x32" href="/small.png">
        <link rel="shortcut icon" href="/plain.ico">
        <LINK href='/touch.png?w=180&amp;h=180' rel='apple-touch-icon'>
        <link rel=icon sizes=96x96 href=/96.png>
        <link rel="icon" href="/192.png" sizes="192x192">
        """
    #expect(SiteIcon.links(in: html, of: page).map(\.absoluteString) == [
        "https://example.com/192.png", "https://example.com/96.png", "https://example.com/touch.png?w=180&h=180",
        "https://example.com/plain.ico", "https://example.com/small.png"
    ])
    let drawn = #"<link rel="apple-touch-icon" href="/t.png"><link rel="icon" href="data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg'/%3E">"#
    #expect(SiteIcon.links(in: drawn, of: page).first?.absoluteString
        == "data:image/svg+xml,%3Csvg%20xmlns='http://www.w3.org/2000/svg'/%3E")
}
