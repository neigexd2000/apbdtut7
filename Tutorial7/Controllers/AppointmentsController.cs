using Microsoft.AspNetCore.Mvc;
using Tutorial7.DTOs;
using Tutorial7.Services;

namespace Tutorial7.Controllers;

[Route("api/appointments")]
[ApiController]
public class AppointmentsController : ControllerBase
{
    private readonly IAppointmentsService _service;

    public AppointmentsController(IAppointmentsService service)
    {
        _service = service;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll(
        [FromQuery] string? status,
        [FromQuery] string? patientLastName)
    {
        var appointments = await _service.GetAllAppointmentsAsync(status, patientLastName);
        return Ok(appointments);
    }

    [HttpGet("{idAppointment:int}")]
    public async Task<IActionResult> GetById(int idAppointment)
    {
        var appointment = await _service.GetAppointmentByIdAsync(idAppointment);
        if (appointment is null)
            return NotFound(new ErrorResponseDto($"Appointment with id {idAppointment} not found."));

        return Ok(appointment);
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateAppointmentRequestDto dto)
    {
        try
        {
            var newId = await _service.CreateAppointmentAsync(dto);
            return CreatedAtAction(nameof(GetById), new { idAppointment = newId }, new { IdAppointment = newId });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ErrorResponseDto(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ErrorResponseDto(ex.Message));
        }
    }
    [HttpPut("{idAppointment:int}")]
    public async Task<IActionResult> Update(int idAppointment, [FromBody] UpdateAppointmentRequestDto dto)
    {
        try
        {
            var found = await _service.UpdateAppointmentAsync(idAppointment, dto);
            if (!found)
                return NotFound(new ErrorResponseDto($"Appointment with id {idAppointment} not found."));

            return Ok();
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new ErrorResponseDto(ex.Message));
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ErrorResponseDto(ex.Message));
        }
    }

    [HttpDelete("{idAppointment:int}")]
    public async Task<IActionResult> Delete(int idAppointment)
    {
        try
        {
            var found = await _service.DeleteAppointmentAsync(idAppointment);
            if (!found)
                return NotFound(new ErrorResponseDto($"Appointment with id {idAppointment} not found."));

            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return Conflict(new ErrorResponseDto(ex.Message));
        }
    }
}