# FastLinQ Monitor

A .NET 10 monitor for Linux systems with Marvell/QLogic FastLinQ adapters
using the qede driver. The ASP.NET Core dashboard polls .NET agents over HTTPS
and shows adapter inventory, per-interface firmware and link state, and
charts for throughput, pause frames, and discards.

The agent runs without root and uses Linux sysfs, ethtool, and devlink.
Each node has its own bearer token and a verified TLS certificate. The
dashboard initiates outbound requests. A shared C# project defines the
versioned GET /api/v1/snapshots response and supplies the JSON serializer
metadata used by both processes.

## Build

Run dotnet build -c Release from the solution directory. To build the web
container locally:

    docker build -t fastlinq-monitor-web .

The GitHub Actions workflow publishes the web container to
ghcr.io/carbonneuron/fastlinq-monitor-web with a tag derived from the source
commit. Deployments can pin the resulting manifest digest.

Publish the self-contained Linux AMD64 agent:

    dotnet publish src/FastLinQMonitor.Agent -c Release -r linux-x64 --self-contained

Use --sample on the published agent to print one local snapshot and exit.
The deploy directory contains a systemd unit that uses a dynamic,
unprivileged service user.

## Configure

Keep credentials and TLS keys in the deployment environment.

- Agent: set FASTLINQ_NODE_ID, FASTLINQ_AGENT_TOKEN, and Kestrel's HTTPS
  endpoint. Provide the TLS certificate and private key. The example
  systemd unit loads them from /etc/fastlinq-monitor.
- Dashboard: set Monitor__DashboardUsername, Monitor__DashboardPassword,
  Monitor__StatePath, and Monitor__Targets__0__NodeId,
  Monitor__Targets__0__Endpoint, and Monitor__Targets__0__Token. A target
  can additionally specify Monitor__Targets__0__TrustCertificate for a
  private trust anchor. Number additional targets consecutively.
- Mount a persistent local volume for SQLite and ASP.NET Core Data
  Protection keys. Run one dashboard replica per database. Use a secure
  tunnel or an HTTPS reverse proxy to reach the dashboard.

The agent keeps source counters nullable so an unsupported statistic is
distinguishable from zero. The dashboard calculates rates from consecutive
samples within the same boot and shows a gap across resets or missed polls.

## Authentik

For a dashboard behind Traefik Authentik forward auth, set
Monitor__UseForwardAuth=true. The dashboard uses X-authentik-username and
X-authentik-uid from the proxy. Restrict all backend ingress to the trusted
proxy and configure it to strip inbound identity headers and replace them
with the verified values from Authentik. Configure this for WebSocket
requests as well as page requests.

## Physical ports and iSCSI

The adapter map groups Linux interfaces and FastLinQ offload functions by
card and physical port. Linux-reported physical ports take precedence.
For drivers that omit physical numbering, import the vendor's inventory:

    QCScli -protocol local 'list -f BDF devcon' | python3 deploy/import-qcs-topology.py > topology.json

Install the JSON on the node and set FASTLINQ_TOPOLOGY_FILE to that file
in the agent's environment. The import defaults to PCI domain 0000.
A PCI function or a Linux device name alone cannot establish a jack number.

The unprivileged agent reads iSCSI hosts, active sessions, portals, and
individual SCSI paths from sysfs. It shows kernel block I/O and SCSI errors
per path. For protocol counters, optionally install deploy/read-iscsi-stats.py
under /opt/fastlinq-monitor and enable fastlinq-iscsi-stats.timer with its
corresponding service. This separate, one-shot root service runs only the
fixed read-only iscsiadm statistics query. The agent reads the allowlisted
counters from its local report. Session metadata and protocol counters are
shown from the most recent snapshot. Ethernet chart history stays separate.
