using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlowFocus.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTaskPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Tasks_CreatedDate",
                table: "Tasks",
                column: "CreatedDate");

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_Status_CompletedDate",
                table: "Tasks",
                columns: new[] { "Status", "CompletedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Tasks_Status_ScheduledDate",
                table: "Tasks",
                columns: new[] { "Status", "ScheduledDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Tasks_CreatedDate",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_Status_CompletedDate",
                table: "Tasks");

            migrationBuilder.DropIndex(
                name: "IX_Tasks_Status_ScheduledDate",
                table: "Tasks");
        }
    }
}
