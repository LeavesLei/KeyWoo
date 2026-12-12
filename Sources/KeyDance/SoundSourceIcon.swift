import SwiftUI

/// The studio and quick panel identify the same recording with the same glyph.
struct SoundSourceIcon: View {
    let style: KeyboardSoundStyle
    let pointSize: CGFloat

    private enum Engraving { case mahjong, typewriter, woodblock }
    private enum Mark { case engraved(Engraving), symbol(String) }

    var body: some View {
        Group {
            switch mark {
            case .symbol(let name):
                Image(systemName: name)
                    .font(.system(size: pointSize, weight: .medium))
            case .engraved(let motif):
                engraving(motif)
            }
        }
        .frame(width: pointSize * 1.45, height: pointSize * 1.2)
        .accessibilityHidden(true)
    }

    private var mark: Mark {
        switch style {
        case .mahjong, .mahjongTiles: return .engraved(.mahjong)
        case .typewriter, .hermes: return .engraved(.typewriter)
        case .macbookPro: return .symbol("laptopcomputer")
        case .bubble: return .symbol("bubbles.and.sparkles")
        case .woodblock: return .engraved(.woodblock)
        case .paper: return .symbol("doc.on.doc")
        case .raindrop: return .symbol("drop")
        case .brick: return .symbol("cube")
        case .arcade: return .symbol("gamecontroller")
        case .laser: return .symbol("laser.burst")
        case .streetBeat: return .symbol("metronome")
        case .woodDesk: return .symbol("table.furniture")
        default: return .symbol("keyboard")
        }
    }

    private func engraving(_ motif: Engraving) -> some View {
        Canvas { context, size in
            let scale = min(size.width / 24, size.height / 20)
            context.translateBy(x: (size.width - 24 * scale) / 2, y: (size.height - 20 * scale) / 2)
            context.scaleBy(x: scale, y: scale)
            let stroke = StrokeStyle(lineWidth: 1.65, lineCap: .round, lineJoin: .round)
            switch motif {
            case .typewriter:
                // Paper, platen, and a single row of keys stay legible at menu size.
                context.stroke(Path(roundedRect: CGRect(x: 6.5, y: 1.5, width: 11, height: 8),
                                    cornerRadius: 1.2), with: .foreground, style: stroke)
                var platen = Path()
                platen.move(to: CGPoint(x: 3.5, y: 8.4))
                platen.addLine(to: CGPoint(x: 20.5, y: 8.4))
                context.stroke(platen, with: .foreground, style: stroke)
                var base = Path()
                base.move(to: CGPoint(x: 6, y: 11))
                base.addLine(to: CGPoint(x: 18, y: 11))
                base.addLine(to: CGPoint(x: 21, y: 17.7))
                base.addLine(to: CGPoint(x: 3, y: 17.7))
                base.closeSubpath()
                context.stroke(base, with: .foreground, style: stroke)
                for x in [8, 12, 16] {
                    context.fill(Path(ellipseIn: CGRect(x: CGFloat(x) - 0.85, y: 13.65, width: 1.7, height: 1.7)), with: .foreground)
                }
            case .woodblock:
                // A raised mallet and hollow slit describe the wooden percussion block.
                var shell = Path()
                shell.move(to: CGPoint(x: 2, y: 12.4))
                shell.addQuadCurve(to: CGPoint(x: 18.8, y: 12.4), control: CGPoint(x: 9.8, y: 2.1))
                shell.addQuadCurve(to: CGPoint(x: 15.4, y: 17.9), control: CGPoint(x: 21.0, y: 16.0))
                shell.addLine(to: CGPoint(x: 5.8, y: 17.9))
                shell.addQuadCurve(to: CGPoint(x: 2, y: 12.4), control: CGPoint(x: 1.0, y: 17.6))
                shell.closeSubpath()
                context.stroke(shell, with: .foreground, style: stroke)
                var marks = Path()
                marks.move(to: CGPoint(x: 2.5, y: 13.5))
                marks.addLine(to: CGPoint(x: 9.4, y: 13.5))
                marks.move(to: CGPoint(x: 15.7, y: 5.0))
                marks.addLine(to: CGPoint(x: 21.8, y: 1.8))
                context.stroke(marks, with: .foreground, style: stroke)
                context.fill(Path(ellipseIn: CGRect(x: 12.7, y: 3.4, width: 4.9, height: 4.9)), with: .foreground)
            case .mahjong:
                // Three recessed pips distinguish the Mahjong tile from a keycap.
                let tile = CGRect(x: 6.2, y: 1.15, width: 11.6, height: 17.7)
                context.stroke(Path(roundedRect: tile, cornerRadius: 2.5), with: .foreground, style: stroke)
                for center in [CGPoint(x: 10, y: 5.8), CGPoint(x: 12, y: 10), CGPoint(x: 14, y: 14.2)] {
                    context.fill(Path(ellipseIn: CGRect(x: center.x - 1.35, y: center.y - 1.35, width: 2.7, height: 2.7)), with: .foreground)
                }
            }
        }
        .frame(width: pointSize * 1.3, height: pointSize * 1.1)
    }
}
