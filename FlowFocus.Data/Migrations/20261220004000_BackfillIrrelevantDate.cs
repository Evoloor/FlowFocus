using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlowFocus.Data.Migrations
{
    /// <inheritdoc />
    public partial class BackfillIrrelevantDate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
                UPDATE Tasks
                SET IrrelevantDate = CASE
                    WHEN LastChangesOn IS NOT NULL AND LastChangesOn > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', LastChangesOn)
                    WHEN ScheduledDate IS NOT NULL AND ScheduledDate > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', ScheduledDate)
                    WHEN CreatedDate IS NOT NULL AND CreatedDate > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', CreatedDate)
                    ELSE NULL
                END
                WHERE Status = 3 AND IrrelevantDate IS NULL;
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
