// -----------------------------------------------------------------------------
// Project: WikiPeopleCounter
// Copyright (c) 2026
// Author: Evan RIker
// GitHub Account: hutonahill
// Email: evan.k.riker@gmail.com
// 
// License: GNU General Public License
// 
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License version 3 as published by
// the Free Software Foundation.
// 
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
// 
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <https://www.gnu.org/licenses/>.
// -----------------------------------------------------------------------------

namespace WikiDataPeopleCounter;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

public sealed class StreamWorker : IDisposable
{
    private readonly string _filePath;
    private readonly int _maxParallelism;
    private bool _disposed;

    public StreamWorker(string filePath, int maxParallelism = 4) {
        _filePath = filePath;
        _maxParallelism = maxParallelism;
    }

    public async Task StartAsync(int batchSize) {
        if (_disposed) throw new ObjectDisposedException(nameof(StreamWorker));
        
        using DbWorker dbWorker = new ();

        List<Task> tasks = new ();
        using JsonStream stream = new (_filePath, dbWorker.Bookmark);

        int currentBatchSize = 0;

        while (stream.TryReadNext(out JsonElement element) && currentBatchSize < batchSize) {
            // Wait if we have reached max parallel tasks
            while (tasks.Count >= _maxParallelism) {
                Task finished = await Task.WhenAny(tasks);
                tasks.Remove(finished);
            }

            // Launch a new task for processing and pass the DbWorker
            // ReSharper disable once AccessToDisposedClosure 
            // We are awaiting all tasks before the scope ends so we should be fine here. i think.
            Task task = Task.Run(() => GetNameWorker.ProcessObject(element, dbWorker));
            tasks.Add(task);
            currentBatchSize++;
        }

        // Wait for remaining tasks to complete
        await Task.WhenAll(tasks);
        
        dbWorker.Bookmark = stream.GetBookmark();
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;
    }
}