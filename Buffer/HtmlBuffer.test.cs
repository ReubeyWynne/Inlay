using Inlay;

namespace Hyper;

internal sealed partial class HtmlBuffer
{
    public class Companion
    {
        [Test, ForAll(Iterations = 500)]
        public void Bytes(byte[] first, byte[] second)
        {
            using var buf = new HtmlBuffer(1);
            buf.AppendUtf8(first).AppendUtf8(second);
            if (!buf.Written.SequenceEqual(first.Concat(second).ToArray())) throw new Exception("Bytes changed");
        }

        [Test]
        public void GrowthPreservesPrefix()
        {
            using var buf = new HtmlBuffer(1);
            var capacity = buf.buffer.Length;
            buf.Append('x').Append(new string('y', capacity));
            if (buf.buffer.Length <= capacity || buf.Written[0] != 'x')
                throw new Exception("Growth lost the prefix");
        }
    }
}
