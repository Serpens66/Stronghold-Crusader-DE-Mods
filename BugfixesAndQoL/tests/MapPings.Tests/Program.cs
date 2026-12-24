using BugfixesAndQoL.MapPings;

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
}

static void Near(PingPoint point, double x, double y, string scenario) =>
    Check(Math.Abs(point.X - x) < 0.0001 && Math.Abs(point.Y - y) < 0.0001, scenario);

foreach (bool classic in new[] { true, false })
{
    var buttons = new PingMouseButtons(classic);
    Check(buttons.Place == (classic ? 0 : 1) && buttons.Cancel == (classic ? 1 : 0),
        "Ping placement follows the movement button and cancellation the deselection button");
    var owned = new ClickOwnership();
    owned.Claim(buttons.Place);
    Check(owned.Owns(buttons.Place) && !owned.Owns(buttons.Cancel), "Placement claims only its own mouse button");
    owned.EndFrame(buttons.Place == 0, buttons.Place == 1);
    Check(!owned.Active, "The placement release is consumed for either control scheme");
}

var mouse = new ClickOwnership();
mouse.Claim(0);
mouse.RecoverLostRelease(true, false, false, false);
Check(mouse.Owns(0) && !mouse.Owns(1), "Held primary gesture belongs only to map pings");
mouse.RecoverLostRelease(false, true, false, false);
Check(mouse.Owns(0), "The game cannot see the owned release");
mouse.EndFrame(true, false);
Check(!mouse.Active, "The next click belongs to the game");
mouse.Claim(1);
mouse.RecoverLostRelease(false, false, false, true);
Check(mouse.Owns(1), "The game cannot see a cancel gesture's release");
mouse.EndFrame(false, true);
Check(!mouse.Active, "Right-button ownership ends after release");
mouse.Claim(0);
mouse.RecoverLostRelease(false, false, false, false);
Check(!mouse.Active, "A release missed during focus loss does not mask future input");

var session = new PingSession();
session.Begin(100);
session.RecordProbe(7, 200);
Check(session.Accept(7, 200, 100, 1), "Current peer and session accepted");
Check(!session.RecordProbe(7, 200), "Retrying a probe does not reset replay protection");
Check(!session.Confirm(7, 190) && session.Confirm(7, 200), "A stale acknowledgement cannot override a current probe");
Check(!session.Accept(7, 200, 100, 1), "Duplicate cannot play a second sound");
Check(!session.Accept(8, 200, 100, 2), "Unknown transport peer denied");
Check(!session.Accept(7, 201, 100, 2), "Different sender session denied");
Check(session.Accept(7, 200, 100, 3) && !session.Accept(7, 200, 100, 2), "Out of order denied");
session.Begin(101);
session.RecordProbe(7, 202);
Check(!session.Accept(7, 200, 100, 4), "Same-lobby map change discards previous packets");
Check(session.Accept(7, 202, 101, 1), "New map accepts a new sequence");

var a = new PingPoint(100, 200);
var b = new PingPoint(120, 180);
var c = new PingPoint(120, 220);
for (int turn = 0; turn < 4; turn++)
{
    Check(RadarProjection.TryFit(a, b, c, 30, 30, 40, 40, 124, 124, out var projection), "Rotated fit");
    PingPoint inside = b + c - a;
    Near(projection.Pixel(inside.X, inside.Y), 70, 70, "In-view tile");
    PingPoint outside = a + (b - a) * 3;
    Near(projection.Pixel(outside.X, outside.Y), 150, 30, "Off-view tile retains the real center");
    a = Rotate(a);
    b = Rotate(b);
    c = Rotate(c);
}
Check(!RadarProjection.TryFit(a, b, b, 0, 0, 40, 40, 124, 124, out _), "Invalid radar sample rejected");
Check(RadarProjection.TryFit(new PingPoint(0, 0), new PingPoint(20, -20), new PingPoint(20, 20),
    1, 0, 40, 40, 124, 124, out var parity), "Radar parity fixture");
Check(parity.TryAlignPixelCenters(new PingPoint(1, 0), 0, 1, out var evenUnshifted), "Odd row shifted");
Near(evenUnshifted.Pixel(0, 0), 1, 0.5, "Even texture pixel center");
Check(parity.TryAlignPixelCenters(new PingPoint(0, 1), 0, 1, out var evenShifted), "Even row shifted");
Near(evenShifted.Pixel(0, 0), 2, 0.5, "Shifted even texture pixel center");
Click(evenUnshifted, 0.1, 0.5, 0, 0, "Left pixel of an even pair");
Click(evenUnshifted, 1.9, 0.5, 0, 0, "Right pixel of an even pair");
Click(evenUnshifted, 0.1, 1.5, 1, 0, "Filled left edge of an offset row");
Click(evenUnshifted, 2.9, 1.5, 1, 0, "Right pixel of an offset pair");
Click(evenShifted, 0.1, 0.5, 0, 0, "Filled left edge with the opposite phase");
Click(evenShifted, 3.9, 1.5, 1, 0, "Unshifted odd row with the opposite phase");
Check(!evenShifted.TryTile(1, 0.5, out _, out _), "Outside radar edge rejected");
Check(!evenShifted.TryTile(0.5, double.NaN, out _, out _), "Invalid pointer rejected");
Near(RadarProjection.Edge(new PingPoint(186, 62), 124, 124), 124, 62, "Right-edge indicator");
Near(RadarProjection.Edge(new PingPoint(-62, -62), 124, 124), 0, 0, "Corner indicator");
Check(RadarProjection.EdgeOpacity(new PingPoint(124, 62), 124, 124) == 0.5, "Edge fades through boundary");
Check(RadarProjection.EdgeOpacity(new PingPoint(129, 62), 124, 124) == 1, "Off-view indicator is fully visible");
Check(RadarProjection.EdgeOpacity(new PingPoint(119, 62), 124, 124) == 0, "In-view glow fades out");
Console.WriteLine("PASS: gesture ownership, session isolation and radar geometry");

static PingPoint Rotate(PingPoint p) => new PingPoint(-p.Y, p.X);

static void Click(RadarProjection projection, double pixelX, double pixelY, int tileX, int tileY, string scenario) =>
    Check(projection.TryTile(pixelX / 124, pixelY / 124, out int x, out int y) && x == tileX && y == tileY, scenario);
