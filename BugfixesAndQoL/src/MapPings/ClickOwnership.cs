namespace BugfixesAndQoL.MapPings
{
    internal readonly struct PingMouseButtons
    {
        internal int Place { get; }
        internal int Cancel { get; }

        internal PingMouseButtons(bool classicControls)
        {
            Place = classicControls ? 0 : 1;
            Cancel = classicControls ? 1 : 0;
        }
    }

    internal sealed class ClickOwnership
    {
        private bool left, right;
        internal bool Active => left || right;

        internal void Claim(int button)
        {
            if (button == 0) left = true;
            else if (button == 1) right = true;
        }

        internal bool Owns(int button) => button == 0 ? left : button == 1 && right;

        internal void EndFrame(bool leftUp, bool rightUp)
        {
            if (leftUp) left = false;
            if (rightUp) right = false;
        }

        internal void RecoverLostRelease(bool leftHeld, bool leftUp, bool rightHeld, bool rightUp) =>
            EndFrame(!leftHeld && !leftUp, !rightHeld && !rightUp);

        internal void Clear() => left = right = false;
    }
}
