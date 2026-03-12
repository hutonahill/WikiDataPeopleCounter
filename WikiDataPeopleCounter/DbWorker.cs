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

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace WikiDataPeopleCounter;

public class DbWorker : IDisposable {
    private readonly BlockingCollection<DbRequest> _queue = new();
    private readonly DatabaseLayer _db = new ();
    private readonly Task _workerTask;
    private bool _disposed;
    private readonly CancellationTokenSource _cts = new();
    
    public string? Bookmark { get; set; }
    
    public DbWorker() {
        // Start a transaction immediately
        _db.StartTransaction();
        
        Bookmark = _db.GetBookmark();
        
        // Start background task to process queue
        _workerTask = Task.Run(ProcessQueueAsync, _cts.Token);
    }
    
    public void Enqueue(DbRequest request) {
        if (_disposed) throw new ObjectDisposedException(nameof(DbWorker));
        _queue.Add(request);
    }
    
    private async Task ProcessQueueAsync() {
        int waitTime = 50;        // start with 50ms
        int incrementTime = 50;   // increment if nothing is received
        int maxWaitTime = 10000;  // max wait 10s
        
        while (!_cts.Token.IsCancellationRequested) {
            try {
                // Use TryTake with 0 timeout so we don’t block; if empty, wait async
                if (!_queue.TryTake(out DbRequest? request, 5, _cts.Token)) {
                    await Task.Delay(waitTime, _cts.Token);
                    waitTime = Math.Min(waitTime + incrementTime, maxWaitTime);
                    if (waitTime == maxWaitTime) {
                        Console.WriteLine("DbWorker at maximum wait time.");
                    }
                }
                else {
                    // Reset wait after getting an item
                    waitTime = incrementTime;
                    
                    // Add the name (handles upsert internally)
                    _db.AddName(request.Name);
                }
            }
            catch (OperationCanceledException) {
                // Shutdown requested
                break;
            }
            catch (Exception ex) {
                // Log errors but continue processing
                await Console.Error.WriteLineAsync($"Error processing DB request: {ex}");
            }
        }
        
        // Commit any remaining changes before exiting
        if (_db.IsTransacting()) {
            _db.Commit();
        }
    }
    
    public void Dispose() {
        if (_disposed) return;
        
        _disposed = true;
        
        // Stop the worker
        _cts.Cancel();
        _queue.CompleteAdding();
        
        try {
            _workerTask.Wait(); // Wait for background task to finish
        }
        catch (AggregateException) {
            // ignore
        }
        
        if (Bookmark != null) {
            _db.SaveBookmark(Bookmark ?? throw new UnreachableException("Just checked this is not null."));
        }
        
        // Commit any remaining changes
        if (_db.IsTransacting()) {
            _db.Commit();
        }
        
        _db.Dispose();
        
        _cts.Dispose();
    }
}

public class DbRequest(string name) {
    public string Name { get; init; } = name;
}