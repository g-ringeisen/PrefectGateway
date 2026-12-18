using System;
using System.Collections.Generic;
using System.Text;
using WurthFrance.Web.PrefectGateway.Models;

namespace WurthFrance.Web.PrefectGateway.Services;

public interface IPrefectWorkspaceService
{
    Task<IPrefectWorkspace?> GetWorkspaceAsync(Guid workspaceId, CancellationToken cancellationToken = default);
}