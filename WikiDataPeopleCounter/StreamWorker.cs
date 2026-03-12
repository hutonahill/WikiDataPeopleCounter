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

using System.Reflection.Metadata.Ecma335;

namespace WikiDataPeopleCounter;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;

public sealed class StreamWorker : IDisposable {
    private readonly string _filePath;
    private readonly int _maxParallelism;
    private readonly CancellationTokenSource _cts = new();
    private bool _disposed;
    
    public StreamWorker(string filePath, int maxParallelism = 4){
        _filePath = filePath;
        _maxParallelism = maxParallelism;
    }
    
    public async Task StartAsync(int batchSize){
        if(_disposed) throw new ObjectDisposedException(nameof(StreamWorker));
        
        CancellationToken token = _cts.Token;
        
        using DbWorker dbWorker = new();
        List<Task> tasks = new();
        using JsonStream stream = new(_filePath);
        
        JsonElement target = default;
        
        if(dbWorker.Bookmark != null){
            bool searching = true;
          
        
        int currentBatchSize = 0;
        
        string? currentBookmark = null;
        
        while(!token.IsCancellationRequested &&
            stream.TryReadNext(out target) &&
            currentBatchSize < batchSize
        ) {
            currentBookmark = target.GetId();
            while(tasks.Count >= _maxParallelism && !token.IsCancellationRequested){
                Task finished = await Task.WhenAny(tasks);
                tasks.Remove(finished);
            }
            
            // I am not worried about the dbWorker being disposed in the outer scope.
            // If StreamWorker.Dispose gets called, dbWorker will be disposed, and that means
            // I don't want the GetNameWorker to be sending stuff to it.
            Task task = Task.Run(() => GetNameWorker.ProcessObject(target, dbWorker), token);
            tasks.Add(task);
            
            currentBatchSize++;
        }
        
        await Task.WhenAll(tasks);
        
        if(!token.IsCancellationRequested){
            dbWorker.Bookmark = currentBookmark;
        }  
            while(searching && !token.IsCancellationRequested){
                if(!stream.TryReadNext(out target)){
                    break;
                }
                
                if(target.HasId(dbWorker.Bookmark)){
                    searching = false;
                }
            }
        }
    }
    
    public void Dispose(){
        if(_disposed) return;
        
        _cts.Cancel();
        _cts.Dispose();
        
        _disposed = true;
    }
}

public static class Util {
    public static bool HasId(this JsonElement target, string id) {
        if(target.TryGetProperty("id", out JsonElement value)) {
            if (value.ValueKind != JsonValueKind.String) {
                throw new InvalidDataException(
                    $"Expected property 'id' to be a string but found '{value.ValueKind}'."
                );
            }
            
            return value.GetString() == id;
        }
        
        // build a list of existing properties
        List<string> properties = new ();
        foreach(JsonProperty prop in target.EnumerateObject()){
            properties.Add($"{prop.Name} ({prop.Value.ValueKind})");
        }

        
        throw new InvalidDataException(
            $"Property 'id' not found. Available properties: {string.Join(", ", properties)}"
        );
    }
    
    public static string GetId(this JsonElement target) {
        if(target.TryGetProperty("id", out JsonElement value)) {
            if (value.ValueKind != JsonValueKind.String) {
                throw new InvalidDataException(
                    $"Expected property 'id' to be a string but found '{value.ValueKind}'."
                );
            }
            
            return value.GetString() ?? throw new InvalidOperationException("Id is null.");
        }
        
        // build a list of existing properties
        List<string> properties = new ();
        foreach(JsonProperty prop in target.EnumerateObject()){
            properties.Add($"{prop.Name} ({prop.Value.ValueKind})");
        }
        
        throw new InvalidDataException(
            $"Property 'id' not found. Available properties: {string.Join(", ", properties)}"
        );
    }
}