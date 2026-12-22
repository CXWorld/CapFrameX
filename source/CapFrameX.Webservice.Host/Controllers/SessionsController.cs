using CapFrameX.Webservice.Data.Queries;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace CapFrameX.Webservice.Host.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class SessionsController: ControllerBase
    {
        private readonly IMediator _mediator;

        public SessionsController(IMediator mediator)
        {
            _mediator = mediator;
        }

		/// <summary>
		/// The sessions of every user that match the filters, for the website's session archive. Until
		/// 2026-12-22 it answered without a sign-in, although it returns the comments, and an upload only
		/// promises an ID to share.
		/// </summary>
		[Authorize]
		[HttpGet]
		public async Task<IActionResult> GetUserCollections([FromQuery] string cpu, [FromQuery] string gpu, [FromQuery] string mainboard, [FromQuery] string ram, [FromQuery] string gameName, [FromQuery] string comment)
		{
			try
			{
				var result = await _mediator.Send(new SearchSessionsQuery()
				{
					Cpu = cpu,
					Gpu = gpu,
					Mainbaord = mainboard,
					GameName = gameName,
					Ram = ram,
					Comment = comment
				});
				return Ok(result);
			}
			catch
			{
				return BadRequest();
			}
		}
	}
}
