namespace ArchiLog.Protocol;

public enum RingBufferMode
{
    Empty = 0,
    Full = 1
}

/// <summary>
/// Port of libdivecomputer ringbuffer.c distance arithmetic.
/// </summary>
public static class RingBuffer
{
    public static int Distance(int a, int b, RingBufferMode mode, int begin, int end)
    {
        if (end <= begin)
            throw new ArgumentException("Ringbuffer end must be greater than begin.");

        int n = end - begin;
        int result;
        if (a > b)
        {
            int m = (a - b) % n;
            result = m != 0 ? n - m : 0;
        }
        else
        {
            result = (b - a) % n;
        }

        if (result == 0)
        {
            return mode == RingBufferMode.Empty ? 0 : n;
        }

        return result;
    }
}
