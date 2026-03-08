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
using System.IO;
using Microsoft.Data.Sqlite;

public sealed class DatabaseLayer : IDisposable {
    public const string DatabaseFileName = "project.db";

    // Table and column name constants
    public const string TableName_Name = "Name";
    public const string ColumnName_Id = "Id";
    public const string ColumnName_Value = "Value";
    public const string ColumnName_Counter = "Counter";

    public const string TableName_ProjectState = "ProjectState";
    public const string ColumnName_Bookmark = "Bookmark";

    private readonly object _lock = new ();
    private SqliteConnection? _connection;
    private long? _cachedBookmark;
    private bool _disposed;
    
    private SqliteTransaction? _transaction;

    public DatabaseLayer() {
        InitializeDatabase();
    }

    private void InitializeDatabase() {
        
        bool fileExists = File.Exists(DatabaseFileName);
        
        lock (_lock) { // Lock is technically not needed but is here just in case.
            if (fileExists) {
                if (!HasValidSQLiteHeader(DatabaseFileName)) {
                    throw new InvalidOperationException(
                        $"Database file '{DatabaseFileName}' exists but does not have a valid SQLite header.");
                }
                
                SqliteConnection? testConnection = null;
                try {
                    testConnection = new SqliteConnection($"Data Source={DatabaseFileName};Mode=ReadOnly;");
                    testConnection.Open();
                }
                catch (Exception ex) {
                    throw new InvalidOperationException(
                        $"Database file '{DatabaseFileName}' exists but could not be opened as a valid SQLite database: {ex.Message}", ex);
                }
                finally {
                    if (testConnection != null) {
                        if (testConnection.State != System.Data.ConnectionState.Closed) {
                            testConnection.Close();
                        }
                        testConnection.Dispose();
                    }
                }
            }
            
            string connectionString = $"Data Source={DatabaseFileName};Pooling=False;";
            
            _connection = new SqliteConnection(connectionString);
            _connection.Open();
            
            if (!fileExists) {
                CreateSchema();
            }
            else {
                ValidateSchema();
            }
        }
    }

    private static bool HasValidSQLiteHeader(string filePath) {
        byte[] header = new byte[16];
        try {
            using FileStream fs = new (filePath, FileMode.Open, FileAccess.Read);
            if (fs.Read(header, 0, 16) != 16) {
                return false;
            }
        }
        catch (Exception e){
            Console.WriteLine($"Exception caught when attempting to access Database: \n\t{e.Message}");
            return false;
        }

        string headerText = System.Text.Encoding.ASCII.GetString(header);
        Console.WriteLine(headerText);
        return headerText == "SQLite format 3\0";
    }

    private void CreateSchema() {
        string sql = $@"
            CREATE TABLE {TableName_Name} (
                {ColumnName_Id} INTEGER PRIMARY KEY AUTOINCREMENT,
                {ColumnName_Value} TEXT NOT NULL UNIQUE,
                {ColumnName_Counter} INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX idx_name_value ON {TableName_Name}({ColumnName_Value});

            CREATE TABLE {TableName_ProjectState} (
                {ColumnName_Id} INTEGER PRIMARY KEY CHECK({ColumnName_Id} = 1),
                {ColumnName_Bookmark} INTEGER
            );

            INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark})
            VALUES (1, NULL);
        ";

        using SqliteCommand command = new (sql, _connection, _transaction);
        command.ExecuteNonQuery();
    }

    private void ValidateSchema() {
        EnsureTableExists(TableName_Name);
        EnsureColumnExists(TableName_Name, ColumnName_Value);
        EnsureColumnExists(TableName_Name, ColumnName_Id);
        EnsureColumnExists(TableName_Name, ColumnName_Counter);
        
        EnsureTableExists(TableName_ProjectState);
        EnsureColumnExists(TableName_ProjectState, ColumnName_Id);
        EnsureColumnExists(TableName_ProjectState, ColumnName_Bookmark);
        
        EnsureProjectStateRowExists();
    }

    private void EnsureTableExists(string tableName) {
        lock (_lock) {
            const string tableKey = "@table";
            using SqliteCommand command = new (
                $"SELECT name FROM sqlite_master WHERE type='table' AND name={tableKey};", 
                _connection,
                _transaction
            );
            
            command.Parameters.AddWithValue(tableKey, tableName);
    
            object? result = command.ExecuteScalar();
            if (result == null) {
                throw new InvalidOperationException($"Required table '{tableName}' is missing from the database.");
            }
        }
        
        
    }
    
    private void EnsureColumnExists(string tableName, string columnName) {
        lock (_lock) {
            EnsureNotDisposed();
            
            string sql = $"PRAGMA table_info({tableName});";
            using SqliteCommand command = new (sql, _connection, _transaction);
            using SqliteDataReader reader = command.ExecuteReader();
            
            bool found = false;
            while (reader.Read()) {
                string currentColumn = reader.GetString(reader.GetOrdinal("name"));
                if (string.Equals(currentColumn, columnName, StringComparison.OrdinalIgnoreCase)) {
                    found = true;
                    break;
                }
            }
            
            if (!found)
            {
                throw new InvalidOperationException(
                    $"Column '{columnName}' does not exist in table '{tableName}'.");
            }
        }
    }

    private void EnsureProjectStateRowExists() {
        using SqliteCommand command = new (
            $"SELECT COUNT(*) FROM {TableName_ProjectState} WHERE {ColumnName_Id} = 1;", 
            _connection,
            _transaction
        );
        long count = (long)command.ExecuteScalar()!;
        if (count == 0) {
            using var insert = new SqliteCommand(
                $"INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark}) VALUES (1, NULL);",
                _connection,
                _transaction
            );
            insert.ExecuteNonQuery();
        }
    }

    public long GetBookmark() {
        lock (_lock) {
            EnsureNotDisposed();

            if (_cachedBookmark.HasValue) {
                return _cachedBookmark.Value;
            }

            using SqliteCommand command = new (
                $"SELECT {ColumnName_Bookmark} FROM {TableName_ProjectState} WHERE {ColumnName_Id} = 1;",
                _connection, 
                _transaction
            );
            object? result = command.ExecuteScalar();

            long bookmark = (result != null && result != DBNull.Value) ? Convert.ToInt64(result) : 0;
            _cachedBookmark = bookmark;
            return bookmark;
        }
    }

    public void SaveBookmark(long bookmark) {
        lock (_lock) {
            EnsureNotDisposed();
            
            const string bookmarkFlag = "@bookmark";
            
            string sql = $@"
                INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark})
                VALUES (1, {bookmarkFlag})
                ON CONFLICT({ColumnName_Id}) DO UPDATE SET {ColumnName_Bookmark} = excluded.{ColumnName_Bookmark};
            ";

            using SqliteCommand command = new (sql, _connection, _transaction);
            command.Parameters.AddWithValue(bookmarkFlag, bookmark);
            command.ExecuteNonQuery();

            _cachedBookmark = null;
        }
    }
    
    /// <summary>
    /// Adds a name to the Name table. If the name exists, increments its counter.
    /// Must be called inside a transaction for batch performance.
    /// </summary>
    public void AddName(string name) {
        if (string.IsNullOrWhiteSpace(name)) return;
        
        lock (_lock) {
            EnsureNotDisposed();
            
            const string paramName = "@name";
            
            string sql = $@"
                INSERT INTO {TableName_Name}({ColumnName_Value}, {ColumnName_Counter})
                VALUES ({paramName}, 1)
                ON CONFLICT({ColumnName_Value}) DO UPDATE SET {ColumnName_Counter} = {ColumnName_Counter} + 1;
            ";
            
            using var command = new SqliteCommand(sql, _connection!, _transaction);
            command.Parameters.AddWithValue(paramName, name);
            command.ExecuteNonQuery();
        }
    }
    
    public List<List<string>> ExecuteQuery(string sql, params SqliteParameter[] parameters) {
        lock (_lock) {
            EnsureNotDisposed();
            
            List<List<string>> result = new ();
            
            using SqliteCommand command = new (sql, _connection, _transaction);
            
            if (parameters.Length > 0) {
                command.Parameters.AddRange(parameters);
            }
            
            using SqliteDataReader reader = command.ExecuteReader();
            
            while (reader.Read()) {
                List<string> row = new ();
                
                for (int i = 0; i < reader.FieldCount; i++) {
                    if (reader.IsDBNull(i)) {
                        row.Add(string.Empty);
                    }
                    else {
                        row.Add(reader.GetValue(i).ToString() ?? string.Empty);
                    }
                }
                
                result.Add(row);
            }
            
            return result;
        }
    }
    
    public int ExecuteNonQuery(string sql, params SqliteParameter[] parameters) {
        lock (_lock) {
            EnsureNotDisposed();
            using SqliteCommand command = new (sql, _connection, _transaction);
            
            command.Parameters.AddRange(parameters);
            
            return command.ExecuteNonQuery();
        }
    }
    
    public T ExecuteScalar<T>(string sql, params SqliteParameter[] parameters) {
        lock (_lock) {
            EnsureNotDisposed();
            
            using var command = new SqliteCommand(sql, _connection, _transaction);
            command.Parameters.AddRange(parameters);
            
            object? result = command.ExecuteScalar();
            
            if (result == null || result == DBNull.Value)
                return default!;
            
            return (T)Convert.ChangeType(result, typeof(T));
        }
    }
    
    /// <summary>
    /// Starts a transaction if one is not already active.
    /// </summary>
    public void StartTransaction() {
        lock (_lock) {
            EnsureNotDisposed();
            
            if (_transaction == null) {
                _transaction = _connection!.BeginTransaction();
            }
        }
    }
    
    /// <summary>
    /// Commits the active transaction, if any.
    /// </summary>
    public void Commit() {
        lock (_lock) {
            EnsureNotDisposed();
            
            if (_transaction != null) {
                _transaction.Commit();
                _transaction.Dispose();
                _transaction = null;
            }
        }
    }
    
    /// <summary>
    /// Returns true if a transaction is currently active.
    /// </summary>
    public bool IsTransacting() {
        lock (_lock) {
            return _transaction != null;
        }
    }
    
    private void EnsureNotDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(DatabaseLayer));
        }
    }

    public void Dispose() {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing) {
        if (_disposed) {
            return;
        }

        if (disposing) {
            lock (_lock) {
                if (_connection != null) {
                    if (_connection.State != System.Data.ConnectionState.Closed) {
                        _connection.Close();
                    }

                    _connection.Dispose();
                    _connection = null;
                }

                _cachedBookmark = null;
            }
        }

        _disposed = true;
    }

    ~DatabaseLayer() {
        Dispose(false);
    }
}