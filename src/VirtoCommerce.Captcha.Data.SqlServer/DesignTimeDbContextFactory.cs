using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using VirtoCommerce.Captcha.Data.Repositories;

namespace VirtoCommerce.Captcha.Data.SqlServer;

public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CaptchaDbContext>
{
    public CaptchaDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<CaptchaDbContext>();
        var connectionString = args.Length != 0 ? args[0] : "Server=(local);User=virto;Password=virto;Database=VirtoCommerce3;";

        builder.UseSqlServer(
            connectionString,
            options => options.MigrationsAssembly(typeof(SqlServerDataAssemblyMarker).Assembly.GetName().Name));

        return new CaptchaDbContext(builder.Options);
    }
}
