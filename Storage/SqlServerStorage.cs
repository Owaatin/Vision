using System.Collections.Generic;
using System.Threading.Tasks;
using AutoCell.Demo.Models;
using Microsoft.Data.SqlClient;

namespace AutoCell.Demo.Storage
{
  public class SqlServerStorage
  {
    private readonly string _conn;
    public SqlServerStorage(string connectionString){ _conn = connectionString; }

    public async Task EnsureTableAsync()
    {
      var sql = @"
IF OBJECT_ID(N'dbo.detection_records', N'U') IS NULL
BEGIN
  CREATE TABLE dbo.detection_records(
    id BIGINT IDENTITY(1,1) PRIMARY KEY,
    time DATETIME2 NOT NULL,
    x FLOAT NOT NULL,
    y FLOAT NOT NULL,
    score FLOAT NOT NULL,
    status NVARCHAR(16) NOT NULL,
    notes NVARCHAR(255) NULL
  );
END";
      await using var conn = new SqlConnection(_conn);
      await conn.OpenAsync();
      await using var cmd = new SqlCommand(sql, conn);
      await cmd.ExecuteNonQueryAsync();
    }

    public async Task InsertAsync(DetectionRecord r)
    {
      const string sql = @"INSERT INTO dbo.detection_records(time,x,y,score,status,notes)
                           VALUES(@t,@x,@y,@s,@st,@n)";
      await using var conn = new SqlConnection(_conn);
      await conn.OpenAsync();
      await using var cmd = new SqlCommand(sql, conn);
      cmd.Parameters.AddWithValue("@t", r.Time);
      cmd.Parameters.AddWithValue("@x", r.X);
      cmd.Parameters.AddWithValue("@y", r.Y);
      cmd.Parameters.AddWithValue("@s", r.Score);
      cmd.Parameters.AddWithValue("@st", r.Status ?? "");
      cmd.Parameters.AddWithValue("@n", r.Notes ?? "");
      await cmd.ExecuteNonQueryAsync();
    }

    public async Task<List<DetectionRecord>> GetRecentAsync(int take=100)
    {
      var list = new List<DetectionRecord>();
      const string sql = @"SELECT TOP (@take) time,x,y,score,status,notes
                           FROM dbo.detection_records
                           ORDER BY id DESC";
      await using var conn = new SqlConnection(_conn);
      await conn.OpenAsync();
      await using var cmd = new SqlCommand(sql, conn);
      cmd.Parameters.AddWithValue("@take", take);
      await using var reader = await cmd.ExecuteReaderAsync();
      while (await reader.ReadAsync())
      {
        list.Add(new DetectionRecord{
          Time = reader.GetDateTime(0),
          X = reader.GetDouble(1),
          Y = reader.GetDouble(2),
          Score = reader.GetDouble(3),
          Status = reader.GetString(4),
          Notes = reader.IsDBNull(5) ? "" : reader.GetString(5)
        });
      }
      return list;
    }
  }
}
