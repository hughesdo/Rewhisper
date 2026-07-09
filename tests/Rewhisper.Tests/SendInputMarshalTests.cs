using Rewhisper.Core.TextInsertion;
using Xunit;

namespace Rewhisper.Tests;

public class SendInputMarshalTests
{
    /// <summary>
    /// Regression guard for the auto-paste bug: the INPUT union must be sized to its largest
    /// member (MOUSEINPUT) so Marshal.SizeOf<INPUT> equals the OS sizeof(INPUT) — 40 on x64,
    /// 28 on x86. If it doesn't, SendInput fails with ERROR_INVALID_PARAMETER and pastes
    /// nothing (the failure is runtime-only; the struct compiles at any size).
    /// </summary>
    [Fact]
    public void InputStruct_MarshaledSize_MatchesOsExpectation()
    {
        int expected = IntPtr.Size == 8 ? 40 : 28;
        Assert.Equal(expected, ClipboardPasteInsertionStrategy.MarshaledInputSize);
    }
}
