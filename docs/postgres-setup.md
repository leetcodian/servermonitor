# PostgreSQL Setup

Database name for this setup is `servers`.

```sql
CREATE DATABASE servers;
```

Connect to it:

```sql
\c servers;
```

If you want to create it from the Windows command line with `psql`:

```powershell
psql -U postgres -h localhost -p 5432 -c "CREATE DATABASE servers;"
```

Load the schema:

```powershell
psql -U postgres -h localhost -p 5432 -d servers -f database/schema.sql
```

Optional verification:

```sql
\dt
select * from servers;
```
