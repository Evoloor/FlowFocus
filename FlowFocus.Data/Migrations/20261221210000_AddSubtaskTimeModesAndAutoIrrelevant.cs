using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FlowFocus.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSubtaskTimeModesAndAutoIrrelevant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsAutoIrrelevant",
                table: "Subtasks",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "SuppressCompleteWithOpenSubtasksWarning",
                table: "Settings",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // 1. Заполняем отсутствующую дату завершения у уже выполненных подзадач.
            migrationBuilder.Sql(@"
                UPDATE Subtasks
                SET CompletedDate = COALESCE(
                    CASE WHEN LastChangesOn IS NOT NULL AND LastChangesOn > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', LastChangesOn) END,
                    (SELECT CASE
                        WHEN t.CompletedDate IS NOT NULL AND t.CompletedDate > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', t.CompletedDate)
                        WHEN t.LastChangesOn IS NOT NULL AND t.LastChangesOn > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', t.LastChangesOn)
                        WHEN t.CreatedDate IS NOT NULL AND t.CreatedDate > '0001-01-02' THEN strftime('%Y-%m-%d 00:00:00', t.CreatedDate)
                     END FROM Tasks t WHERE t.Id = Subtasks.ParentTaskId),
                    strftime('%Y-%m-%d 00:00:00', date('now', 'localtime', '-' || COALESCE((SELECT DayStartHour FROM Settings WHERE Id = 1), 5) || ' hours', '-1 day'))
                )
                WHERE Status = 2 AND CompletedDate IS NULL;
            ");

            // 2. Если дата завершения старой выполненной подзадачи попадает на текущий туду-день или позже —
            // сдвигаем на вчерашний туду-день, чтобы обновление не съедало лимит на сегодня.
            migrationBuilder.Sql(@"
                UPDATE Subtasks
                SET CompletedDate = strftime('%Y-%m-%d 00:00:00', date('now', 'localtime', '-' || COALESCE((SELECT DayStartHour FROM Settings WHERE Id = 1), 5) || ' hours', '-1 day'))
                WHERE Status = 2
                  AND CompletedDate IS NOT NULL
                  AND date(CompletedDate) >= date('now', 'localtime', '-' || COALESCE((SELECT DayStartHour FROM Settings WHERE Id = 1), 5) || ' hours');
            ");

            // 3. Открытые подзадачи уже завершённых задач автоматически переводим в неактуальные с флагом IsAutoIrrelevant.
            migrationBuilder.Sql(@"
                UPDATE Subtasks
                SET Status = 3,
                    IsAutoIrrelevant = 1,
                    CompletedDate = NULL
                WHERE Status IN (0, 1, 4)
                  AND ParentTaskId IN (SELECT Id FROM Tasks WHERE Status = 2);
            ");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsAutoIrrelevant",
                table: "Subtasks");

            migrationBuilder.DropColumn(
                name: "SuppressCompleteWithOpenSubtasksWarning",
                table: "Settings");
        }
    }
}
