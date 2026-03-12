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
    private string? _cachedBookmark;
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
                    Console.WriteLine($"Database file '{DatabaseFileName}' exists but does not have a " +
                                      $"valid SQLite header. Deleting file and rebuilding database");
                    
                    File.Delete(DatabaseFileName);
                    
                    using SqliteConnection tempConnection = new (new SqliteConnectionStringBuilder {
                        DataSource = DatabaseFileName,
                        Mode = SqliteOpenMode.ReadWriteCreate
                    }.ToString());
                    
                    tempConnection.Open();
                    
                    CreateSchema(tempConnection);
                    tempConnection.Close();
                }
                
                if (IsDatabaseInUse(DatabaseFileName)) {
                    throw new InvalidOperationException(
                        $"Database file '{DatabaseFileName}' is currently in use by another process and cannot be opened.");
                }
            }
            
            string connectionString = new SqliteConnectionStringBuilder {
                Pooling = false,
                DataSource = DatabaseFileName,
                Mode = SqliteOpenMode.ReadWriteCreate
            }.ToString();
            
            _connection = new SqliteConnection(connectionString);
            _connection.Open();
            
            if (!fileExists) {
                CreateSchema(_connection);
            }
            else {
                ValidateSchema(_connection);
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
        catch (IOException e) when (e.Message.Contains("because it is being used by another process.")) {
            Console.WriteLine("File being used by another process.");
            Environment.Exit(1);
            return true;
        }
        catch (Exception e){
            Console.WriteLine($"Exception caught when attempting to access Database: \n\t{e.Message}");
            return false;
        }

        string headerText = System.Text.Encoding.ASCII.GetString(header);
        Console.WriteLine(headerText);
        return headerText == "SQLite format 3\0";
    }
    
    private static bool IsDatabaseInUse(string filePath) {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Database file not found", filePath);
        
        try {
            // Try opening the database in exclusive mode
            using SqliteConnection connection = new (
                new SqliteConnectionStringBuilder {
                    DataSource = filePath,
                    Mode = SqliteOpenMode.ReadWriteCreate,
                    Cache = SqliteCacheMode.Private
                    
                }.ToString()
            );
            
            connection.Open();
            
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA locking_mode=EXCLUSIVE;";
            command.ExecuteNonQuery();
            connection.Close();
            
            // If we got this far, we could lock the DB exclusively
            return false;
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 5 || ex.SqliteErrorCode == 6) {
            // SQLITE_BUSY = 5, SQLITE_LOCKED = 6
            return true;
        }
        catch {
            // Other exceptions, treat as in use
            return true;
        }
    }

    private void CreateSchema(SqliteConnection connection, SqliteTransaction? transaction = null) {
        string sql = $@"
            CREATE TABLE {TableName_Name} (
                {ColumnName_Id} INTEGER PRIMARY KEY AUTOINCREMENT,
                {ColumnName_Value} TEXT NOT NULL UNIQUE,
                {ColumnName_Counter} INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX idx_name_value ON {TableName_Name}({ColumnName_Value});

            CREATE TABLE {TableName_ProjectState} (
                {ColumnName_Id} INTEGER PRIMARY KEY CHECK({ColumnName_Id} = 1),
                {ColumnName_Bookmark} TEXT
            );

            INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark})
            VALUES (1, NULL);
        ";

        using SqliteCommand command = new (sql, connection, transaction);
        command.ExecuteNonQuery();
    }

    private void ValidateSchema(SqliteConnection connection, SqliteTransaction? transaction = null) {
        
        try {
            EnsureTableExists(TableName_Name, connection, transaction);
            EnsureColumnExists(TableName_Name, ColumnName_Value, connection, transaction);
            EnsureColumnExists(TableName_Name, ColumnName_Id, connection, transaction);
            EnsureColumnExists(TableName_Name, ColumnName_Counter, connection, transaction);
            
            EnsureTableExists(TableName_ProjectState, connection, transaction);
            EnsureColumnExists(TableName_ProjectState, ColumnName_Id, connection, transaction);
            EnsureColumnExists(TableName_ProjectState, ColumnName_Bookmark, connection, transaction);
            
            EnsureProjectStateRowExists();
        }
        catch (InvalidDatabaseException e) {
            Console.WriteLine($"{e.Message}. Rebuilding the database.");
            DropAllTables();
            CreateSchema(connection, transaction);
        }
    }
    
    public void DropAllTables() {
        lock (_lock) {
            EnsureNotDisposed();
            
            if (_connection == null) return;
            
            // Start a transaction for safety
            StartTransaction();
            
            // Get all user tables
            List<string> tables = new ();
            using (SqliteCommand cmd = new (
                       // Notice this creates a vulnerability where tables beginning with sqlite_ won't be targeted by this.
                       // Probably fine, but something to notice.
                       "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%';", 
                       _connection,
                       _transaction
                   )
            ) {
                using SqliteDataReader reader = cmd.ExecuteReader();
                while (reader.Read()) {
                    tables.Add(reader.GetString(0));
                }
            }
            
            // Drop each table
            foreach (string table in tables) {
                using SqliteCommand dropCmd = new ($"DROP TABLE IF EXISTS {table};", _connection, _transaction);
                dropCmd.ExecuteNonQuery();
            }
            
            Commit(); // Commit the transaction
        }
    }

    private void EnsureTableExists(string tableName, SqliteConnection connection, SqliteTransaction? transaction = null) {
        lock (_lock) {
            const string tableKey = "@table";
            using SqliteCommand command = new (
                $"SELECT name FROM sqlite_master WHERE type='table' AND name={tableKey};", 
                connection, transaction
            );
            
            command.Parameters.AddWithValue(tableKey, tableName);
    
            object? result = command.ExecuteScalar();
            if (result == null) {
                throw new InvalidDatabaseException($"Required table '{tableName}' is missing from the database.");
            }
        }
        
        
    }
    
    private void EnsureColumnExists(string tableName, string columnName, SqliteConnection connection, SqliteTransaction? transaction = null) {
        lock (_lock) {
            EnsureNotDisposed();
            
            string sql = $"PRAGMA table_info({tableName});";
            using SqliteCommand command = new (sql, connection, transaction);
            using SqliteDataReader reader = command.ExecuteReader();
            
            bool found = false;
            while (reader.Read()) {
                string currentColumn = reader.GetString(reader.GetOrdinal("name"));
                if (string.Equals(currentColumn, columnName, StringComparison.OrdinalIgnoreCase)) {
                    found = true;
                    break;
                }
            }
            
            if (!found) {
                throw new InvalidDatabaseException(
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
            using SqliteCommand insert = new (
                $"INSERT INTO {TableName_ProjectState}({ColumnName_Id}, {ColumnName_Bookmark}) VALUES (1, NULL);",
                _connection,
                _transaction
            );
            insert.ExecuteNonQuery();
        }
    }

    public string? GetBookmark() {
        lock (_lock) {
            EnsureNotDisposed();

            if (!string.IsNullOrEmpty(_cachedBookmark)) {
                return _cachedBookmark;
            }

            using SqliteCommand command = new (
                $"SELECT {ColumnName_Bookmark} FROM {TableName_ProjectState} WHERE {ColumnName_Id} = 1;",
                _connection, 
                _transaction
            );
            object? result = command.ExecuteScalar();
            
            if (!(result is null or DBNull) && result is string) {
                throw new InvalidOperationException(
                    $"Expected the database to return a string but got a '{result.GetType()}' instead."
                );
            }
            
            string? bookmark = result != DBNull.Value
                ? (string?) result
                : null;   
            
            _cachedBookmark = bookmark;
            return bookmark;
        }
    }

    public void SaveBookmark(string? bookmark) {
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

public class InvalidDatabaseException(string message) : Exception(message){}