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
| `Operator` | The same, and start and cancel runs, change schedules |
| `Admin` | The same, and manage providers, connections and policy |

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
available. The same settings work as environment variables: `Access__Tokens__0__Name`. A change needs a restart.

The Host does not start if the version or a key is unknown, or a value is not valid. The message names the place and not the value.

## Checking

```bash
curl -H "Authorization: Bearer $token" http://localhost:5380/api/v1/me
```

| Answer | Meaning |
|---|---|
| 401 | No token, an unknown token or an expired one |
| 403 | The object is visible, the role is not enough |
| 404 | No such object, or it is outside the grant |

## Network

In local mode the Host listens on the loopback interface only and refuses to start on another one. In a container this is impossible:
publish the port as `127.0.0.1:5380:8080` and set `Access__AllowNonLoopback=true`. There is no TLS in the Host.

## Development

Aspire creates new tokens for the workspace `demo` on every start. They are the parameters `access-token` (administrator) and
`viewer-token` in the dashboard.
