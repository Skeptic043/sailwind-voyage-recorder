using System.IO;
using System.Text;

namespace VoyageRecorder
{
    /// <summary>
    /// Keeps one log parsed between reads, so a long log is read in full once and after that only its new lines are.
    /// </summary>
    internal sealed class LogCache
    {
        private string path;
        private long offset;
        private VoyageExport.LogParser parser;

        public void Clear() => parser = null;

        /// <summary>The log as <see cref="VoyageExport.ParseJsonl"/> reads it. The result is the caller's to keep.</summary>
        public VoyageExport.ParsedLog Read(string file)
        {
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                if (parser == null || path != file || stream.Length < offset) Start(file);
                string added = ReadFrom(stream);
                // An undo takes back a mark read earlier, so the log is read again without it.
                if (!parser.Append(added))
                {
                    Start(file);
                    added = ReadFrom(stream);
                    parser.Append(added);
                }
                VoyageExport.ParsedLog log = parser.Log.Copy();
                // A line cut short, as by a crash, is finished by the next write, so it can't be kept.
                if (added.Length > 0 && added[added.Length - 1] != '\n') Clear();
                return log;
            }
        }

        private void Start(string file)
        {
            path = file;
            offset = 0;
            parser = new VoyageExport.LogParser();
        }

        private string ReadFrom(FileStream stream)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            string text = new StreamReader(stream, Encoding.UTF8).ReadToEnd();
            offset = stream.Position;
            return text;
        }
    }
}
