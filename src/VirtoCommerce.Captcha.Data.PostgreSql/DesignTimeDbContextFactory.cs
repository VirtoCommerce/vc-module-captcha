using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using VirtoCommerce.Captcha.Data.Repositories;

namespace VirtoCommerce.Captcha.Data.PostgreSql;

public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<CaptchaDbContext>
{
    public CaptchaDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<CaptchaDbContext>();
        var connectionString = args.Length != 0 ? args[0] : "Server=localhost;Username=virto;Password=virto;Database=VirtoCommerce3;";

        builder.UseNpgsql(
            connectionString,
            options => options.MigrationsAssembly(typeof(PostgreSqlDataAssemblyMarker).Assembly.GetName().Name));

        return new CaptchaDbContext(builder.Options);
    }
}
