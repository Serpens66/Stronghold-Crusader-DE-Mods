using InGameTestFramework;

int checkedCases = 0;
void Check(string name, bool expected, params bool[] facts)
{
    bool actual = BaselineMovingTargetProof.IsComplete(facts[0], facts[1], facts[2], facts[3], facts[4],
        facts[5], facts[6], facts[7], facts[8]);
    if (actual != expected) throw new InvalidOperationException(name + ": expected " + expected);
    checkedCases++;
}

// Facts are independently chosen evidence states, not copied native path calculations.
Check("continuous exact unit order after landing", true, true, true, false, true, true, true, false, true, true);
Check("accepted native follow-up after landing", true, true, true, false, true, true, false, true, true, true);
Check("old initial assignment alone cannot prove continuation", false, true, true, false, true, true, false, false, true, true);
Check("damage without ladder entry is insufficient", false, false, true, false, true, true, true, true, true, true);
Check("damage before landing is insufficient", false, true, false, false, true, true, true, true, true, true);
Check("lost defender is not a successful chase", false, true, true, true, true, true, true, true, true, true);
Check("rejected first input cannot be rescued by later contact", false, true, true, false, false, true, true, true, true, true);
Check("suppressed damage is not real contact", false, true, true, false, true, false, true, true, true, true);
Check("dead or reused slot invalidates the preservation window", false, true, true, false, true, true, true, true, false, true);
Check("early contact cannot shorten observation", false, true, true, false, true, true, true, true, true, false);
Console.WriteLine("PASS: " + checkedCases + " moving-target proof boundaries; no game started.");
