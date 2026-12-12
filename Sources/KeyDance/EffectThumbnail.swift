import SwiftUI

/// A still frame of each effect, legible at the smallest size of the chooser.
struct EffectThumbnail: View {
    let style: RhythmVisualStyle

    private let cyan = Color(red: 0.36, green: 0.87, blue: 0.94)
    private let blue = Color(red: 0.42, green: 0.65, blue: 1)
    private let violet = Color(red: 0.70, green: 0.59, blue: 0.99)
    private let ink = Color(red: 0.06, green: 0.08, blue: 0.14)

    var body: some View {
        Canvas { context, size in
            let surface = Path(roundedRect: CGRect(origin: .zero, size: size),
                               cornerRadius: 6.5, style: .continuous)
            context.clip(to: surface)
            context.fill(surface, with: .linearGradient(Gradient(colors: [
                Color(red: 0.10, green: 0.14, blue: 0.20),
                Color(red: 0.13, green: 0.15, blue: 0.23)
            ]), startPoint: .zero, endPoint: CGPoint(x: size.width, y: size.height)))

            // Fit the complete illustration, including its glow, on compact cards.
            let scale = min(size.width / 108, size.height / 64)
            context.translateBy(x: (size.width - 108 * scale) / 2, y: (size.height - 64 * scale) / 2)
            context.scaleBy(x: scale, y: scale)
            switch style {
            case .edgeGlow: display(in: &context)
            case .energy: energy(in: &context)
            case .pulse: pulse(in: &context)
            case .burst: burst(in: &context)
            }
        }
    }

    private func spectrum(from start: CGPoint, to end: CGPoint) -> GraphicsContext.Shading {
        .linearGradient(Gradient(colors: [cyan, blue, violet]), startPoint: start, endPoint: end)
    }

    private func display(in context: inout GraphicsContext) {
        let steel = Color(red: 0.59, green: 0.65, blue: 0.76)
        let frame = CGRect(x: 16, y: 8, width: 76, height: 42)
        let monitor = Path(roundedRect: frame, cornerRadius: 4.5, style: .continuous)
        let stand = Path(roundedRect: CGRect(x: 51.5, y: 49, width: 5, height: 6), cornerRadius: 1)
        let foot = Path(roundedRect: CGRect(x: 42, y: 55, width: 24, height: 2.3), cornerRadius: 1.15)
        context.fill(stand, with: .color(steel.opacity(0.65)))
        context.fill(foot, with: .color(steel))
        context.fill(monitor, with: .color(ink))

        var screen = context
        screen.clip(to: monitor)
        for side in 0..<2 {
            var half = screen
            if side == 1 { half.translateBy(x: 108, y: 0); half.scaleBy(x: -1, y: 1) }
            let color = side == 0 ? cyan : violet
            let crest = Path { path in
                path.move(to: CGPoint(x: 16, y: 47))
                path.addQuadCurve(to: CGPoint(x: 29, y: 38), control: CGPoint(x: 23, y: 46))
                path.addQuadCurve(to: CGPoint(x: 39, y: 41.5), control: CGPoint(x: 33, y: 34))
                path.addQuadCurve(to: CGPoint(x: 54, y: 48.5), control: CGPoint(x: 44, y: 48))
            }
            var band = crest
            band.addLine(to: CGPoint(x: 54, y: 51))
            band.addLine(to: CGPoint(x: 16, y: 51))
            band.closeSubpath()
            half.fill(band, with: .linearGradient(Gradient(colors: [color, color.opacity(0.08)]),
                                                  startPoint: CGPoint(x: 32, y: 38), endPoint: CGPoint(x: 32, y: 50)))
            half.drawLayer { glow in
                glow.addFilter(.blur(radius: 3))
                glow.stroke(crest, with: .color(color.opacity(0.80)), lineWidth: 4)
            }
            half.stroke(crest, with: .linearGradient(Gradient(colors: [color.opacity(0.35), color, color.opacity(0.04)]),
                                                     startPoint: CGPoint(x: 16, y: 42), endPoint: CGPoint(x: 54, y: 42)),
                        style: StrokeStyle(lineWidth: 1.6, lineCap: .round))
        }
        context.stroke(monitor, with: .color(steel), lineWidth: 1.4)
    }

    private func energy(in context: inout GraphicsContext) {
        let beam = CGRect(x: 16, y: 28.5, width: 76, height: 7)
        let shape = Path(roundedRect: beam, cornerRadius: 3.5)
        let light = spectrum(from: CGPoint(x: beam.minX, y: 32), to: CGPoint(x: beam.maxX, y: 32))
        context.drawLayer { glow in
            glow.addFilter(.blur(radius: 4))
            glow.opacity = 0.62
            glow.fill(shape, with: light)
        }
        context.fill(shape, with: light)
        context.fill(shape, with: .linearGradient(Gradient(colors: [.white.opacity(0.32), .clear, ink.opacity(0.27)]),
                                                  startPoint: CGPoint(x: 54, y: beam.minY), endPoint: CGPoint(x: 54, y: beam.maxY)))
        let glint = Path(roundedRect: CGRect(x: 72, y: 29.4, width: 14, height: 1.2), cornerRadius: 0.6)
        context.fill(glint, with: .color(.white.opacity(0.62)))
    }

    private func pulse(in context: inout GraphicsContext) {
        let line = Path { p in
            p.move(to: CGPoint(x: 10, y: 40))
            p.addLine(to: CGPoint(x: 33, y: 40))
            p.addCurve(to: CGPoint(x: 52, y: 17), control1: CGPoint(x: 43, y: 40), control2: CGPoint(x: 43, y: 17))
            p.addCurve(to: CGPoint(x: 66, y: 39), control1: CGPoint(x: 60, y: 17), control2: CGPoint(x: 59, y: 34))
            p.addCurve(to: CGPoint(x: 79, y: 40), control1: CGPoint(x: 74, y: 46), control2: CGPoint(x: 73, y: 40))
            p.addLine(to: CGPoint(x: 98, y: 40))
        }
        let light = spectrum(from: CGPoint(x: 17, y: 32), to: CGPoint(x: 90, y: 32))
        context.drawLayer { halo in
            halo.addFilter(.blur(radius: 3))
            halo.opacity = 0.52
            halo.stroke(line, with: light, lineWidth: 4.5)
        }
        context.stroke(line, with: light, style: StrokeStyle(lineWidth: 2.6, lineCap: .round, lineJoin: .round))
    }

    private func burst(in context: inout GraphicsContext) {
        func key(_ legend: String, x: CGFloat, y: CGFloat, tilt: Double, color: Color) {
            var layer = context
            layer.translateBy(x: x, y: y)
            layer.rotate(by: .degrees(tilt))
            let face = CGRect(x: -12, y: -12, width: 24, height: 23)
            layer.fill(Path(roundedRect: face.offsetBy(dx: 0, dy: 3), cornerRadius: 4.7),
                       with: .color(color.opacity(0.58)))
            let cap = Path(roundedRect: face, cornerRadius: 4.7, style: .continuous)
            layer.fill(cap, with: .color(ink))
            layer.fill(cap, with: .linearGradient(Gradient(colors: [color.opacity(0.43), color.opacity(0.13)]),
                                                  startPoint: CGPoint(x: -8, y: -12), endPoint: CGPoint(x: 8, y: 12)))
            layer.stroke(cap, with: .color(color), lineWidth: 1.25)
            layer.draw(Text(verbatim: legend).font(.system(size: 13, weight: .semibold, design: .rounded))
                .foregroundStyle(.white), at: CGPoint(x: 0, y: -0.7))
        }
        key("A", x: 31, y: 35, tilt: -8, color: cyan)
        key("S", x: 58, y: 29, tilt: 8, color: violet)

        for (x, y, width, height, tilt) in [(78.0, 17.0, 7.0, 4.0, -36.0),
                                             (86.0, 29.0, 9.0, 3.8, -6.0),
                                             (79.0, 41.0, 5.0, 5.0, 23.0)] {
            var shard = context
            shard.translateBy(x: x, y: y)
            shard.rotate(by: .degrees(tilt))
            let rect = CGRect(x: -width / 2, y: -height / 2, width: width, height: height)
            shard.fill(Path(roundedRect: rect, cornerRadius: 1), with: .color(violet))
        }
    }
}
