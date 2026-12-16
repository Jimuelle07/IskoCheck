using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace IskoCheck.Web.Data;

public class SqlServerAppDbContextFactory : IDesignTimeDbContextFactory<SqlServerAppDbContext>
{
    public SqlServerAppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<SqlServerAppDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=IskoCheck_SqlServer;Trusted_Connection=True;TrustServerCertificate=True")
            .Options;
        return new SqlServerAppDbContext(options);
    }
}
