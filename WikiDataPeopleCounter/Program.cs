using System.Text.Json;
using SharpCompress.Compressors.BZip2;

namespace WikiDataPeopleCounter;

class Program {
    private const string WikidataFile = @"Example.json.bz2";
    private const int BatchSize = 8;

    public static async Task Main() {
        StreamWorker worker = new (WikidataFile, 6);
        while (true) {
            await worker.StartAsync(BatchSize);
            Console.WriteLine($"finished batch of {BatchSize:N0}.");
            break; // This is just to kick us out after the first batch for testing.
        }
    }
}