using System.Runtime.InteropServices;
using EZLogin.Core.Interop;

namespace EZLogin.Core.Tests;

public sealed class NativeStructLayoutTests
{
    [Fact]
    public void InputStruct_SizeOn64Bit_Is40Bytes()
    {
        if (IntPtr.Size == 8)
        {
            Assert.Equal(40, Marshal.SizeOf<INPUT>());
        }
    }

    [Theory]
    [InlineData('a', false, false, false)]
    [InlineData('a', false, true, true)]
    [InlineData('A', true, false, true)]
    [InlineData('A', true, true, false)]
    [InlineData('!', true, true, true)]
    [InlineData('1', false, true, false)]
    public void ResolveCharShift_HandlesCapsLockCorrectly(char ch, bool vkShift, bool capsLock, bool expected)
    {
        Assert.Equal(expected, Win32InputService.ResolveCharShift(ch, vkShift, capsLock));
    }
}
