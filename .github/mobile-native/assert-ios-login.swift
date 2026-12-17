import Foundation
import Vision

let input = URL(fileURLWithPath: CommandLine.arguments[1])
let request = VNRecognizeTextRequest()
request.recognitionLevel = .accurate
request.recognitionLanguages = ["en-US"]
try VNImageRequestHandler(url: input).perform([request])

let text = (request.results ?? [])
  .compactMap { $0.topCandidates(1).first?.string.lowercased() }
  .joined(separator: "\n")
let expected = ["organization", "email", "password", "sign in"]
if !expected.allSatisfy({ text.contains($0) }) {
  exit(1)
}
