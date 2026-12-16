using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace IskoCheck.Web.Data;

public static class DbErrors
{
    // True when a save failed on a unique index (duplicate office/window name, duplicate
    // ExternalId, one confirmation per device per window per day).
    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
        || ex.InnerException is Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 };
}
