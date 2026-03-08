
namespace WikiDataPeopleCounter;

using System.Text.Json;
using SharpCompress.Compressors.BZip2;

public sealed class JsonStream : IDisposable {
    private readonly FileStream _fileStream;
    private readonly BZip2Stream _bzStream;
    private readonly StreamReader _reader;
    
    private bool _disposed;
    
    public long Position => _fileStream.Position;
    
    public JsonStream(string filePath, long? startPosition = null) {
        _fileStream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
        
        if (startPosition.HasValue) {
            _fileStream.Seek(startPosition.Value, SeekOrigin.Begin);
        }
        
        _bzStream = BZip2Stream.Create(
            _fileStream,
            SharpCompress.Compressors.CompressionMode.Decompress,
            false
        );
        _reader = new StreamReader(_bzStream);
    }
    
    public bool TryReadNext(out JsonElement element) {
        element = default;
        
        string? line = _reader.ReadLine();
        
        if (line == null) {
            return false;
        }
        
        line = line.Trim();
        
        // Skip array markers
        if (line == "[" || line == "]") {
            return TryReadNext(out element);
        }
        
        // Remove trailing comma between JSON objects
        if (line.EndsWith(",")) {
            line = line.Substring(0, line.Length - 1);
        }
        
        try {
            using JsonDocument doc = JsonDocument.Parse(line);
            element = doc.RootElement.Clone();
            return true;
        }
        catch {
            return false;
        }
    }
    
    public long GetBookmark() {
        return _fileStream.Position;
    }
    
    public void Dispose() {
        if (!_disposed) {
            _disposed = true;
            _reader.Dispose();
            _bzStream.Dispose();
            _fileStream.Dispose();
        }
    }
}