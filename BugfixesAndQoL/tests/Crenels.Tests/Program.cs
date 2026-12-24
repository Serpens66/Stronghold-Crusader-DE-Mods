using BugfixesAndQoL.Crenels;

// Offline checks of the crenel rules: activation and per-cell gates of the checkerboard and the
// diagonal fix, neighbour adoption, release of former diagonal pieces and the diagonal target heights.
// The runtime (CrenelRuntime) only wires these pure decisions to native layers and events.

static void Check(bool success, string scenario)
{
    if (!success) throw new InvalidOperationException(scenario);
    Console.WriteLine("ok  " + scenario);
}

// Activation: the fix alone activates the runtime in every mode, the editor included.
foreach (bool editor in new[] { false, true })
    foreach (bool modeKnown in new[] { false, true })
        foreach (bool human in new[] { false, true })
            foreach (bool ai in new[] { false, true })
                foreach (bool fix in new[] { false, true })
                {
                    bool expected = editor ? ai || fix : modeKnown && (human || ai || fix);
                    Check(CrenelPolicy.ActivationAllowed(editor, modeKnown, human, ai, fix) == expected,
                        $"activation editor={editor} modeKnown={modeKnown} human={human} ai={ai} fix={fix}");
                }

// Owner groups of the checkerboard are unchanged by the fix.
Check(CrenelPolicy.OwnerManaged(false, true, false, true, false), "human owner managed by the human checkerboard");
Check(!CrenelPolicy.OwnerManaged(false, true, true, true, false), "AI owner not managed by the human checkerboard");
Check(CrenelPolicy.OwnerManaged(false, true, true, false, true), "AI owner managed by the AI checkerboard");
Check(!CrenelPolicy.OwnerManaged(false, false, false, true, true), "invalid player never managed by owner");
Check(CrenelPolicy.OwnerManaged(true, false, false, false, true) && !CrenelPolicy.OwnerManaged(true, true, false, true, false),
    "editor crenels belong to the AI (+Editor) group only");

// A diagonal row of three pieces (screen-horizontal) and a separate axis row.
var world = new FakeWorld();
world.Crenel(10, 10, owner: 2); world.Crenel(11, 11, owner: 2); world.Crenel(12, 12, owner: 2);
world.Crenel(20, 10, owner: 2); world.Crenel(21, 10, owner: 2); world.Crenel(22, 10, owner: 2);
var read = CrenelPolicy.Reader(world);
CrenelCell diagonal = read(11, 11), axis = read(21, 10), ground = read(30, 30);

foreach (bool ownerManaged in new[] { false, true })
    foreach (bool fix in new[] { false, true })
    {
        Check(CrenelPolicy.Manageable(read, diagonal, ownerManaged, fix) == (ownerManaged || fix),
            $"diagonal piece gate ownerManaged={ownerManaged} fix={fix}");
        Check(CrenelPolicy.Manageable(read, axis, ownerManaged, fix) == ownerManaged,
            $"axis piece stays with the checkerboard ownerManaged={ownerManaged} fix={fix}");
        Check(!CrenelPolicy.Manageable(read, ground, ownerManaged, fix), $"ground is never managed ownerManaged={ownerManaged} fix={fix}");
    }
world.Get(30, 31).Structure = true; world.Crenel(31, 30, owner: 2); world.Get(31, 30).Structure = true; world.Crenel(32, 31, owner: 2);
read = CrenelPolicy.Reader(world);
Check(!CrenelPolicy.Manageable(read, read(31, 30), false, true), "a crenel under a building is no diagonal piece");

// Diagonal pieces alternate along x; both rules use the same target.
for (int x = 10; x <= 12; x++)
    Check(CrenelPolicy.TargetHigh(read, read(x, x)) == ((x & 1) != 0), "diagonal target alternates along x at " + x);
Check(CrenelPolicy.TargetHigh(read, read(21, 10)) == CrenelPolicy.Parity(21, 10), "axis pieces keep map parity");
world.Get(12, 12).Damaged = true; read = CrenelPolicy.Reader(world);
Check(CrenelPolicy.TargetHigh(read, read(12, 12)) == null, "damaged diagonal piece keeps Vanilla's height");
world.Get(12, 12).Damaged = false;

// Neighbour adoption: building the second piece of a diagonal makes the first one diagonal.
world = new FakeWorld();
world.Crenel(40, 40, owner: 3);
read = CrenelPolicy.Reader(world);
Check(!CrenelPolicy.IsDiagonalPiece(read, read(40, 40)), "an isolated piece is not diagonal");
world.Crenel(41, 41, owner: 3);
read = CrenelPolicy.Reader(world);
var managed = new HashSet<int>();
var renormalize = new SortedSet<int>(); var adopt = new List<CrenelCell>();
CrenelPolicy.CollectNeighbours(read, 41, 41, managed.Contains, true, renormalize, adopt);
Check(adopt.Count == 1 && adopt[0].X == 40 && adopt[0].Y == 40 && renormalize.Count == 0,
    "second diagonal piece adopts the unmanaged first piece");
adopt.Clear();
CrenelPolicy.CollectNeighbours(read, 41, 41, managed.Contains, false, renormalize, adopt);
Check(adopt.Count == 0, "without the fix no unmanaged neighbour is adopted");

// Managed neighbours are always normalized again, also when they are no crenel any more.
managed.Add(read(40, 40).Id);
world.Remove(40, 40);
read = CrenelPolicy.Reader(world);
renormalize.Clear(); adopt.Clear();
CrenelPolicy.CollectNeighbours(read, 41, 41, managed.Contains, true, renormalize, adopt);
Check(renormalize.SetEquals(new[] { world.Get(40, 40).Id }) && adopt.Count == 0, "removed managed neighbour is renormalized (dropped)");

// Removing an axis neighbour turns an existing piece into a diagonal piece.
world = new FakeWorld();
world.Crenel(50, 50, owner: 4); world.Crenel(51, 50, owner: 4); world.Crenel(51, 51, owner: 4);
read = CrenelPolicy.Reader(world);
Check(!CrenelPolicy.IsDiagonalPiece(read, read(51, 51)), "piece with an axis neighbour is not diagonal");
world.Remove(51, 50);
read = CrenelPolicy.Reader(world);
managed.Clear(); renormalize.Clear(); adopt.Clear();
CrenelPolicy.CollectNeighbours(read, 51, 50, managed.Contains, true, renormalize, adopt);
Check(adopt.Select(c => (c.X, c.Y)).OrderBy(p => p).SequenceEqual(new[] { (50, 50), (51, 51) }),
    "removing the axis neighbour adopts both remaining pieces, which are diagonal now");

// An unmanaged axis piece next to a change is not adopted by the fix.
world = new FakeWorld();
world.Crenel(60, 60, owner: 1); world.Crenel(61, 60, owner: 1); world.Crenel(62, 61, owner: 1);
read = CrenelPolicy.Reader(world);
managed.Clear(); renormalize.Clear(); adopt.Clear();
CrenelPolicy.CollectNeighbours(read, 62, 61, managed.Contains, true, renormalize, adopt);
Check(adopt.Count == 0, "axis row end next to a new diagonal piece stays unmanaged");

// Release: a former diagonal piece only the fix managed returns to Vanilla's sticky high.
int diagonalShape = 1 << (CrenelPolicy.SignatureNeighbourShift + 5);
int axisShape = (1 << (CrenelPolicy.SignatureNeighbourShift + 1)) | diagonalShape;
Check(CrenelPolicy.WasDiagonalShape(diagonalShape) && !CrenelPolicy.WasDiagonalShape(axisShape) &&
    !CrenelPolicy.WasDiagonalShape(0) && !CrenelPolicy.WasDiagonalShape(-1) &&
    !CrenelPolicy.WasDiagonalShape(diagonalShape | CrenelPolicy.SignatureStructure), "signature diagonal-shape decoding");
var low = new CrenelCell { Id = 1, X = 2, Y = 2, Owner = 1, IsWall = true, IsCrenel = true };
Check(CrenelPolicy.ReleaseHigh(low, false, diagonalShape), "former low diagonal piece of an unmanaged owner is raised");
Check(!CrenelPolicy.ReleaseHigh(low, true, diagonalShape), "checkerboard owner keeps its piece (never released)");
Check(!CrenelPolicy.ReleaseHigh(low, false, axisShape), "an owner group that stopped being managed is never raised");
var high = low.Copy(); high.High = true;
var damaged = low.Copy(); damaged.Damaged = true;
Check(!CrenelPolicy.ReleaseHigh(high, false, diagonalShape) && !CrenelPolicy.ReleaseHigh(damaged, false, diagonalShape),
    "high or damaged pieces are left as they are");

// Signature layout matches IsDiagonalPiece on the same neighbourhood.
world = new FakeWorld();
world.Crenel(70, 70, owner: 1); world.Crenel(71, 71, owner: 1); world.Crenel(69, 71, owner: 1);
read = CrenelPolicy.Reader(world);
Check(CrenelPolicy.WasDiagonalShape(world.Signature(70, 70)) == CrenelPolicy.IsDiagonalPiece(read, read(70, 70)) &&
    CrenelPolicy.IsDiagonalPiece(read, read(70, 70)), "signature of a diagonal piece decodes as diagonal");
world.Crenel(70, 71, owner: 1);
read = CrenelPolicy.Reader(world);
Check(!CrenelPolicy.WasDiagonalShape(world.Signature(70, 70)) && !CrenelPolicy.IsDiagonalPiece(read, read(70, 70)),
    "signature with an axis neighbour decodes as non-diagonal");

// Start scan (diagonal fix without align options): exactly the diagonal pieces, in id order.
world = new FakeWorld();
world.Crenel(5, 5, owner: 1); world.Crenel(6, 6, owner: 5); world.Crenel(7, 7, owner: 2); // diagonal row, mixed owners
world.Crenel(5, 9, owner: 1); world.Crenel(6, 9, owner: 1);                               // axis pair
world.Crenel(9, 1, owner: 1);                                                             // isolated piece
read = CrenelPolicy.Reader(world);
var scanned = world.Cells().Where(c => CrenelPolicy.Crenel(c) && CrenelPolicy.IsDiagonalPiece(read, c)).Select(c => c.Id).ToList();
Check(scanned.SequenceEqual(new[] { world.Get(5, 5).Id, world.Get(6, 6).Id, world.Get(7, 7).Id }),
    "start scan adopts every diagonal piece of every owner and nothing else");
Check(scanned.Select(id => world.ById(id)).All(c => CrenelPolicy.TargetHigh(read, c) == ((c.X & 1) != 0)),
    "adopted diagonal pieces alternate along x");

Console.WriteLine("Crenel policy tests passed.");

sealed class FakeWorld : ICrenelWorld
{
    private const int Size = 100;
    private readonly CrenelCell[] cells = new CrenelCell[Size * Size];

    internal FakeWorld()
    {
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
                cells[y * Size + x] = new CrenelCell { Id = y * Size + x, X = x, Y = y, Owner = 1 };
    }

    internal CrenelCell Get(int x, int y) => cells[y * Size + x];
    internal CrenelCell ById(int id) => cells[id];
    internal IEnumerable<CrenelCell> Cells() => cells;

    internal void Crenel(int x, int y, int owner)
    {
        CrenelCell cell = Get(x, y);
        cell.IsWall = cell.IsCrenel = true; cell.Owner = owner;
        cell.High = CrenelPolicy.Parity(x, y);
    }

    internal void Remove(int x, int y)
    {
        CrenelCell cell = Get(x, y);
        cell.IsWall = cell.IsCrenel = cell.High = false;
    }

    // Same layout as CrenelRuntime.Signature (neighbour and structure bits only).
    internal int Signature(int x, int y)
    {
        int value = Get(x, y).Structure ? CrenelPolicy.SignatureStructure : 0;
        for (int i = 0; i < 8; i++)
            if (TryRead(x + CrenelPolicy.DX[i], y + CrenelPolicy.DY[i], out CrenelCell n) && CrenelPolicy.Crenel(n))
                value |= 1 << (i + CrenelPolicy.SignatureNeighbourShift);
        return value;
    }

    public bool TryRead(int x, int y, out CrenelCell cell)
    {
        cell = null;
        if (x < 0 || y < 0 || x >= Size || y >= Size) return false;
        cell = cells[y * Size + x];
        return true;
    }
}
