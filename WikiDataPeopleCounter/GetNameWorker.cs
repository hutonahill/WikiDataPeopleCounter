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
using System.Text.Json;
using System.Threading.Tasks;

public sealed class GetNameWorker : IDisposable {
    private readonly JsonElement _entity;
    private readonly DbWorker _dbWorker;
    private bool _disposed;

    private GetNameWorker(JsonElement entity, DbWorker dbWorker) {
        _entity = entity;
        _dbWorker = dbWorker;
    }

    public static async Task ProcessObject(JsonElement entity, DbWorker dbWorker) {
        await Task.Yield(); // ensure async context

        using GetNameWorker worker = new (entity, dbWorker);
        worker.Process();
    }

    private void Process() {
        if (_disposed) throw new ObjectDisposedException(nameof(GetNameWorker));

        if (!IsHuman(_entity)) {
            return; // skip non-human entities
        }

        string? name = GetEnglishName(_entity);
        
        if (!string.IsNullOrWhiteSpace(name)) {
            try {
                _dbWorker.Enqueue(new DbRequest(name));
            }
            catch (ObjectDisposedException) {
                // dbWorker has been disposed; skip this request.
            }
        }
    }

    private static bool IsHuman(JsonElement entity) {
        if (!entity.TryGetProperty("claims", out JsonElement claims)) return false;
        if (!claims.TryGetProperty("P31", out JsonElement p31)) return false;

        foreach (JsonElement claim in p31.EnumerateArray()) {
            if (!claim.TryGetProperty("mainsnak", out JsonElement snak)) continue;
            
            if (!snak.TryGetProperty("datavalue", out JsonElement dataValue)) continue;
            
            if (!dataValue.TryGetProperty("value", out JsonElement value)) continue;
            
            if (!value.TryGetProperty("id", out JsonElement id)) continue;

            if (id.GetString() == "Q5") return true;
        }

        return false;
    }

    private static string? GetEnglishName(JsonElement entity) {
        if (!entity.TryGetProperty("labels", out JsonElement labels)) return null;
        
        if (!labels.TryGetProperty("en", out JsonElement en)) return null;
        
        if (!en.TryGetProperty("value", out JsonElement value)) return null;
        

        return value.GetString();
    }

    public void Dispose() {
        _disposed = true;
    }
}