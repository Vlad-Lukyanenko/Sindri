using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sindri.Infrastructure.Persistence
{
    /// <inheritdoc />
    public partial class NormalizeOfficialPanelSource : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Previous releases saved the built-in source as a custom URL on deploy.
            // Normalize it even on installations that now supply a different official URL.
            migrationBuilder.Sql("""
                UPDATE Servers
                SET PanelRepoUrl = NULL, PanelBranch = NULL
                WHERE PanelRepoUrl IS NULL
                    OR trim(PanelRepoUrl) = ''
                    OR rtrim(lower(trim(PanelRepoUrl)), '/') IN (
                        'https://github.com/vlad-lukyanenko/sindri',
                        'https://github.com/vlad-lukyanenko/sindri.git',
                        'http://github.com/vlad-lukyanenko/sindri',
                        'http://github.com/vlad-lukyanenko/sindri.git',
                        'git@github.com:vlad-lukyanenko/sindri',
                        'git@github.com:vlad-lukyanenko/sindri.git'
                    );
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The previous representation also supports NULL. The discarded values
            // cannot be recovered individually.
        }
    }
}
