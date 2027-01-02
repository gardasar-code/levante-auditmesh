[Русский](access.ru.md) | **English**

# Access

Every request to the API and to MCP needs an access token. Only `/health/live`, `/health/ready` and `/api/v1/system` are open.

> Today only **local mode** exists: one machine, a fixed list of tokens. Sign-in through OIDC is planned for shared
> installations. Do not give local mode to a team.

## Roles

| Role | Can |
|---|---|
| `Viewer` | Read |
| `Reviewer` | The same, and triage findings |
| `Operator` | The same, and start and cancel runs, change schedules, and read the state of the installation |
| `Admin` | The same, and manage external sources of the workspace, approve [issues](publishing.md) and [repairs](repairs.md); versions of agents and audit trail of the whole installation |

A role works only in the listed workspaces. A grant can be limited to some repositories; such a caller cannot change the workspace
as a whole. An object outside the grant is answered with "not found".

## Creating a token

```bash
token=$(openssl rand -hex 32)
echo "$token"                                          # keep it in a password manager
printf %s "$token" | openssl dgst -sha256 -r | cut -d' ' -f1   # goes into the configuration
```

```json
{
  "Access": {
    "Version": 1,
    "Tokens": [
      {
        "Name": "anna",
        "Sha256": "<64 hexadecimal characters>",
        "Role": "Operator",
        "ExpiresAt": "2027-06-30T00:00:00Z",
        "Workspaces": [{ "Id": "shop", "Repositories": ["orders-api"] }]
      }
    ]
  }
}
```

`Name` appears in the audit trail. `ExpiresAt` and `Repositories` are optional; without `Repositories` the whole workspace is
available. `McpTools` lists the [tools that change something](mcp.md#tools-that-change-something) for a client of MCP,
`ApprovalTools` those of them that [wait for a person](mcp.md#with-the-approval-of-a-person).

`Configuration__File` names a JSON file with such settings; it wins over environment variables.

The same settings work as environment variables: `Access__Tokens__0__Name`. A change of the file works at once, so to take access back
remove the line. A change of environment variables needs a restart.

The Host does not start if the version or a key is unknown, or a value is not valid. The message names the place and not the value.
If the file becomes invalid while the Host runs, nobody has access until it is corrected; the reason is in the log.

## Checking

```bash
curl -H "Authorization: Bearer $token" http://localhost:5380/api/v1/me
```

| Answer | Meaning |
|---|---|
| 401 | No token, an unknown token or an expired one |
| 403 | The object is visible, the role is not enough |
| 404 | No such object, or it is outside the grant |

## An authorization server for MCP

Remote clients of [MCP](mcp.md) can sign in with OAuth. AuditMesh accepts the tokens of your server and has no accounts of its own:

```json
{
  "Access": {
    "OAuth": {
      "Authority": "https://id.example.com/realms/tools",
      "Resource": "https://audit.example.com/mcp",
      "Principals": [
        {
          "Subject": "7f3c0b52",
          "Name": "anna-editor",
          "Role": "Viewer",
          "Workspaces": [{ "Id": "shop" }]
        }
      ]
    }
  }
}
```

- `Authority` publishes `/.well-known/openid-configuration`. `Resource` is the public address of `/mcp`, and tokens have to be issued for
  exactly this audience.
- `Subject` is the claim `sub`. Whoever is not in the list has no access. The other fields are the same as for a token.
- The scope `auditmesh:read` is required. Tools that change something also need `auditmesh:write`.
- Clients find the server through `/.well-known/oauth-protected-resource/mcp`. A proxy has to pass on the host name and the scheme, and the
  host name has to be in `AllowedHosts`.
- These tokens open only `/mcp`. A change of `Authority` or `Resource` needs a restart, a change of `Principals` does not.

## Network

In local mode the Host listens on the loopback interface only and refuses to start on another one. In a container this is impossible:
publish the port as `127.0.0.1:5380:8080` and set `Access__AllowNonLoopback=true`. There is no TLS in the Host.

## Development

Aspire creates new tokens for the workspace `demo` on every start. They are the parameters `access-token` (administrator) and
`viewer-token` in the dashboard.
