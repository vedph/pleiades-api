using Fusi.Api.Auth.Models;
using Fusi.Api.Auth.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pleiades.Ef.PgSql;
using System;

namespace PleiadesApi.Services;

/// <summary>
/// Application database initializer. When the Pleiades database does not
/// exist, this creates it with its schema (including the auth tables and
/// the text index tables), and then it seeds the stock users. Data are not
/// imported here: this is done in the background by the Pleiades data
/// service initialization (see <c>AddPleiadesServices</c>), so that the API
/// starts serving at once.
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="AppDatabaseInitializer"/>
/// class.
/// </remarks>
/// <param name="serviceProvider">The service provider.</param>
public sealed class AppDatabaseInitializer(IServiceProvider serviceProvider) :
    AuthDatabaseInitializer<NamedUser, IdentityRole, NamedSeededUserOptions>(
        serviceProvider)
{
    /// <summary>
    /// Initializes the user.
    /// </summary>
    /// <param name="user">The user.</param>
    /// <param name="options">The options.</param>
    protected override void InitUser(NamedUser user,
        NamedSeededUserOptions options)
    {
        base.InitUser(user, options);

        user.FirstName = options.FirstName;
        user.LastName = options.LastName;
    }

    /// <summary>
    /// Initializes the database, ensuring that it exists with its schema.
    /// </summary>
    protected override void InitDatabase()
    {
        string name = Configuration.GetValue<string>("DatabaseNames:Data")
            ?? "pleiades";
        string cs = DbConnectionStrings.Build(
            DbConnectionStrings.GetTemplate(Configuration, "Default"), name);
        Logger.LogInformation("Data database: {Database}",
            DbConnectionStrings.Describe(cs));

        new PleiadesSeeder(cs, null, Logger).EnsureDatabase();
    }
}
