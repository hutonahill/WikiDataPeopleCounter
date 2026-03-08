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

public sealed class DatabaseLayer : IDisposable
{
    public const string DatabaseFileName = "project.db";

    // Table and column name constants
    public const string TableName_Name = "Name";
    public const string ColumnName_Id = "Id";
    public const string ColumnName_Value = "Value";
    public const string ColumnName_Counter = "Counter";

    public const string TableName_ProjectState = "ProjectState";
    public const string ColumnName_Bookmark = "Bookmark";

    private readonly object _lock = new object();
    private SqliteConnection? _connection;
    private long? _cachedBookmark;
    private bool _disposed;

    public DatabaseLayer() {
        InitializeDatabase();
    }

    private void InitializeDatabase() {
        bool fileExists = File.Exists(DatabaseFileName);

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

    private static bool HasValidSQLiteHeader(string filePath) {
        byte[] header = new byte[16];
        try {
            using FileStream fs = new (filePath, FileMode.Open, FileAccess.Read);
            if (fs.Read(header, 0, 16) != 16)
            {
                return false;
            }
        }
        catch
        {
            return false;
        }

        string headerText = System.Text.Encoding.ASCII.GetString(header);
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

        using var command = new SqliteCommand(sql, _connection);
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
            using SqliteCommand command = new (
                "SELECT name FROM sqlite_master WHERE type='table' AND name=@table;", 
                _connection
            );
            
            command.Parameters.AddWithValue("@table", tableName);
    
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
            using var command = new SqliteCommand(sql, _connection);
            using var reader = command.ExecuteReader();
            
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

    private void EnsureProjectStateRowExists()
    {
        using var command = new SqliteCommand(
            $"SELECT COUNT(*) FROM {TableName_ProjectState} WHERE {ColumnName_Id} = 1;", _connection);
        long count = (long)command.ExecuteScalar()!;
        if (count == 0)
        {
            using var insert = new SqliteCommand(
                $"INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark}) VALUES (1, NULL);",
                _connection);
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
                _connection);
            object? result = command.ExecuteScalar();

            long bookmark = (result != null && result != DBNull.Value) ? Convert.ToInt64(result) : 0;
            _cachedBookmark = bookmark;
            return bookmark;
        }
    }

    public void SaveBookmark(long bookmark) {
        lock (_lock) {
            EnsureNotDisposed();

            string sql = $@"
                INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark})
                VALUES (1, @bookmark)
                ON CONFLICT({ColumnName_Id}) DO UPDATE SET {ColumnName_Bookmark} = excluded.{ColumnName_Bookmark};
            ";

            using var command = new SqliteCommand(sql, _connection);
            command.Parameters.AddWithValue("@bookmark", bookmark);
            command.ExecuteNonQuery();

            _cachedBookmark = null;
        }
    }

    private void EnsureNotDisposed() {
        if (_disposed) {
            throw new ObjectDisposedException(nameof(DatabaseLayer));
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    private void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            lock (_lock)
            {
                if (_connection != null)
                {
                    if (_connection.State != System.Data.ConnectionState.Closed)
                    {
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

    ~DatabaseLayer()
    {
        Dispose(false);
    }
}