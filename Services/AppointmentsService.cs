using System.Data;
using Microsoft.Data.SqlClient;
using Tutorial7.DTOs;

namespace Tutorial7.Services;

public class AppointmentsService : IAppointmentsService
{
    private readonly string _connectionString;

    public AppointmentsService(IConfiguration configuration)
    {
        _connectionString = configuration.GetConnectionString("DefaultConnection")
                            ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
    }

    // GET /api/appointments
    public async Task<IEnumerable<AppointmentListDto>> GetAllAppointmentsAsync(string? status, string? patientLastName)
    {
        const string query = @"
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                p.FirstName + N' ' + p.LastName AS PatientFullName,
                p.Email AS PatientEmail
            FROM dbo.Appointments a
            JOIN dbo.Patients p ON p.IdPatient = a.IdPatient
            WHERE (@Status IS NULL OR a.Status = @Status)
              AND (@PatientLastName IS NULL OR p.LastName = @PatientLastName)
            ORDER BY a.AppointmentDate;";

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add("@Status", SqlDbType.NVarChar, 50).Value =
            (object?)status ?? DBNull.Value;
        command.Parameters.Add("@PatientLastName", SqlDbType.NVarChar, 100).Value =
            (object?)patientLastName ?? DBNull.Value;

        await using var reader = await command.ExecuteReaderAsync();

        var result = new List<AppointmentListDto>();
        while (await reader.ReadAsync())
        {
            result.Add(new AppointmentListDto
            {
                IdAppointment   = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
                AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
                Status          = reader.GetString(reader.GetOrdinal("Status")),
                Reason          = reader.GetString(reader.GetOrdinal("Reason")),
                PatientFullName = reader.GetString(reader.GetOrdinal("PatientFullName")),
                PatientEmail    = reader.GetString(reader.GetOrdinal("PatientEmail")),
            });
        }

        return result;
    }

    // GET /api/appointments/{idAppointment}
    public async Task<AppointmentDetailsDto?> GetAppointmentByIdAsync(int idAppointment)
    {
        const string query = @"
            SELECT
                a.IdAppointment,
                a.AppointmentDate,
                a.Status,
                a.Reason,
                a.InternalNotes,
                a.CreatedAt,
                p.IdPatient,
                p.FirstName         AS PatientFirstName,
                p.LastName          AS PatientLastName,
                p.Email             AS PatientEmail,
                p.PhoneNumber       AS PatientPhone,
                d.IdDoctor,
                d.FirstName         AS DoctorFirstName,
                d.LastName          AS DoctorLastName,
                d.LicenseNumber,
                s.Name              AS Specialization
            FROM dbo.Appointments a
            JOIN dbo.Patients p          ON p.IdPatient       = a.IdPatient
            JOIN dbo.Doctors  d          ON d.IdDoctor        = a.IdDoctor
            JOIN dbo.Specializations s   ON s.IdSpecialization = d.IdSpecialization
            WHERE a.IdAppointment = @IdAppointment;";

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        await using var command = new SqlCommand(query, connection);
        command.Parameters.Add("@IdAppointment", SqlDbType.Int).Value = idAppointment;

        await using var reader = await command.ExecuteReaderAsync();

        if (!await reader.ReadAsync())
            return null;

        return new AppointmentDetailsDto
        {
            IdAppointment   = reader.GetInt32(reader.GetOrdinal("IdAppointment")),
            AppointmentDate = reader.GetDateTime(reader.GetOrdinal("AppointmentDate")),
            Status          = reader.GetString(reader.GetOrdinal("Status")),
            Reason          = reader.GetString(reader.GetOrdinal("Reason")),
            InternalNotes   = reader.IsDBNull(reader.GetOrdinal("InternalNotes"))
                                  ? null
                                  : reader.GetString(reader.GetOrdinal("InternalNotes")),
            CreatedAt       = reader.GetDateTime(reader.GetOrdinal("CreatedAt")),
            Patient = new PatientInfoDto
            {
                IdPatient   = reader.GetInt32(reader.GetOrdinal("IdPatient")),
                FirstName   = reader.GetString(reader.GetOrdinal("PatientFirstName")),
                LastName    = reader.GetString(reader.GetOrdinal("PatientLastName")),
                Email       = reader.GetString(reader.GetOrdinal("PatientEmail")),
                PhoneNumber = reader.GetString(reader.GetOrdinal("PatientPhone")),
            },
            Doctor = new DoctorInfoDto
            {
                IdDoctor       = reader.GetInt32(reader.GetOrdinal("IdDoctor")),
                FirstName      = reader.GetString(reader.GetOrdinal("DoctorFirstName")),
                LastName       = reader.GetString(reader.GetOrdinal("DoctorLastName")),
                LicenseNumber  = reader.GetString(reader.GetOrdinal("LicenseNumber")),
                Specialization = reader.GetString(reader.GetOrdinal("Specialization")),
            },
        };
    }

    // POST /api/appointments
    public async Task<int> CreateAppointmentAsync(CreateAppointmentRequestDto dto)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        var patientActive = await ScalarBoolAsync(connection,
            "SELECT COUNT(1) FROM dbo.Patients WHERE IdPatient = @Id AND IsActive = 1",
            ("@Id", SqlDbType.Int, (object)dto.IdPatient));

        if (!patientActive)
            throw new ArgumentException("Patient does not exist or is not active.");

        var doctorActive = await ScalarBoolAsync(connection,
            "SELECT COUNT(1) FROM dbo.Doctors WHERE IdDoctor = @Id AND IsActive = 1",
            ("@Id", SqlDbType.Int, (object)dto.IdDoctor));

        if (!doctorActive)
            throw new ArgumentException("Doctor does not exist or is not active.");

        if (dto.AppointmentDate < DateTime.UtcNow)
            throw new ArgumentException("Appointment date cannot be in the past.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new ArgumentException("Reason cannot be empty.");

        if (dto.Reason.Length > 250)
            throw new ArgumentException("Reason cannot exceed 250 characters.");

        var conflict = await ScalarBoolAsync(connection,
            @"SELECT COUNT(1) FROM dbo.Appointments
              WHERE IdDoctor = @IdDoctor
                AND AppointmentDate = @AppointmentDate
                AND Status = 'Scheduled'",
            ("@IdDoctor",        SqlDbType.Int,       (object)dto.IdDoctor),
            ("@AppointmentDate", SqlDbType.DateTime2, (object)dto.AppointmentDate));

        if (conflict)
            throw new InvalidOperationException("The doctor already has a scheduled appointment at that time.");

        const string insertSql = @"
            INSERT INTO dbo.Appointments (IdPatient, IdDoctor, AppointmentDate, Status, Reason, CreatedAt)
            OUTPUT INSERTED.IdAppointment
            VALUES (@IdPatient, @IdDoctor, @AppointmentDate, N'Scheduled', @Reason, GETUTCDATE());";

        await using var cmd = new SqlCommand(insertSql, connection);
        cmd.Parameters.Add("@IdPatient",       SqlDbType.Int).Value            = dto.IdPatient;
        cmd.Parameters.Add("@IdDoctor",        SqlDbType.Int).Value            = dto.IdDoctor;
        cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value      = dto.AppointmentDate;
        cmd.Parameters.Add("@Reason",          SqlDbType.NVarChar, 250).Value  = dto.Reason;

        var newId = await cmd.ExecuteScalarAsync();
        return (int)newId!;
    }

    // PUT /api/appointments/{idAppointment}
    public async Task<bool> UpdateAppointmentAsync(int idAppointment, UpdateAppointmentRequestDto dto)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        string? currentStatus = null;
        DateTime currentDate  = default;

        await using (var fetchCmd = new SqlCommand(
            "SELECT Status, AppointmentDate FROM dbo.Appointments WHERE IdAppointment = @Id", connection))
        {
            fetchCmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
            await using var r = await fetchCmd.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return false;
            currentStatus = r.GetString(0);
            currentDate   = r.GetDateTime(1);
        }

        var patientActive = await ScalarBoolAsync(connection,
            "SELECT COUNT(1) FROM dbo.Patients WHERE IdPatient = @Id AND IsActive = 1",
            ("@Id", SqlDbType.Int, (object)dto.IdPatient));
        if (!patientActive)
            throw new ArgumentException("Patient does not exist or is not active.");

        var doctorActive = await ScalarBoolAsync(connection,
            "SELECT COUNT(1) FROM dbo.Doctors WHERE IdDoctor = @Id AND IsActive = 1",
            ("@Id", SqlDbType.Int, (object)dto.IdDoctor));
        if (!doctorActive)
            throw new ArgumentException("Doctor does not exist or is not active.");

        var validStatuses = new[] { "Scheduled", "Completed", "Cancelled" };
        if (!validStatuses.Contains(dto.Status))
            throw new ArgumentException("Status must be one of: Scheduled, Completed, Cancelled.");

        if (currentStatus == "Completed" && dto.AppointmentDate != currentDate)
            throw new InvalidOperationException("Cannot change the date of a completed appointment.");

        if (string.IsNullOrWhiteSpace(dto.Reason))
            throw new ArgumentException("Reason cannot be empty.");

        if (dto.Reason.Length > 250)
            throw new ArgumentException("Reason cannot exceed 250 characters.");

        var conflict = await ScalarBoolAsync(connection,
            @"SELECT COUNT(1) FROM dbo.Appointments
              WHERE IdDoctor = @IdDoctor
                AND AppointmentDate = @AppointmentDate
                AND Status = 'Scheduled'
                AND IdAppointment <> @IdAppointment",
            ("@IdDoctor",        SqlDbType.Int,       (object)dto.IdDoctor),
            ("@AppointmentDate", SqlDbType.DateTime2, (object)dto.AppointmentDate),
            ("@IdAppointment",   SqlDbType.Int,       (object)idAppointment));

        if (conflict)
            throw new InvalidOperationException("The doctor already has a scheduled appointment at that time.");

        const string updateSql = @"
            UPDATE dbo.Appointments
            SET IdPatient       = @IdPatient,
                IdDoctor        = @IdDoctor,
                AppointmentDate = @AppointmentDate,
                Status          = @Status,
                Reason          = @Reason,
                InternalNotes   = @InternalNotes
            WHERE IdAppointment = @IdAppointment;";

        await using var cmd = new SqlCommand(updateSql, connection);
        cmd.Parameters.Add("@IdPatient",       SqlDbType.Int).Value             = dto.IdPatient;
        cmd.Parameters.Add("@IdDoctor",        SqlDbType.Int).Value             = dto.IdDoctor;
        cmd.Parameters.Add("@AppointmentDate", SqlDbType.DateTime2).Value       = dto.AppointmentDate;
        cmd.Parameters.Add("@Status",          SqlDbType.NVarChar, 50).Value    = dto.Status;
        cmd.Parameters.Add("@Reason",          SqlDbType.NVarChar, 250).Value   = dto.Reason;
        cmd.Parameters.Add("@InternalNotes",   SqlDbType.NVarChar, 500).Value  =
            (object?)dto.InternalNotes ?? DBNull.Value;
        cmd.Parameters.Add("@IdAppointment",   SqlDbType.Int).Value             = idAppointment;

        await cmd.ExecuteNonQueryAsync();
        return true;
    }

    // DELETE /api/appointments/{idAppointment}
    public async Task<bool> DeleteAppointmentAsync(int idAppointment)
    {
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync();

        string? status = null;
        await using (var checkCmd = new SqlCommand(
            "SELECT Status FROM dbo.Appointments WHERE IdAppointment = @Id", connection))
        {
            checkCmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
            var result = await checkCmd.ExecuteScalarAsync();
            if (result is null) return false;
            status = (string)result;
        }

        if (status == "Completed")
            throw new InvalidOperationException("Cannot delete a completed appointment.");

        await using var deleteCmd = new SqlCommand(
            "DELETE FROM dbo.Appointments WHERE IdAppointment = @Id", connection);
        deleteCmd.Parameters.Add("@Id", SqlDbType.Int).Value = idAppointment;
        await deleteCmd.ExecuteNonQueryAsync();

        return true;
    }

    // Helper: returns true when scalar COUNT > 0
    private static async Task<bool> ScalarBoolAsync(
        SqlConnection connection,
        string sql,
        params (string Name, SqlDbType Type, object Value)[] parameters)
    {
        await using var cmd = new SqlCommand(sql, connection);
        foreach (var (name, type, value) in parameters)
            cmd.Parameters.Add(name, type).Value = value;

        var result = await cmd.ExecuteScalarAsync();
        return result is int count && count > 0;
    }
}
