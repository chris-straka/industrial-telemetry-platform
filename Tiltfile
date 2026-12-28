# Build images (2nd arg is dockerfile build context, usually dotnet restore)
docker_build('ingestion-api', '.', dockerfile='src/Industrial.Ingestion.Api/Dockerfile')
docker_build('diagnostics-worker', '.', dockerfile='src/Industrial.Diagnostics.Worker/Dockerfile')
docker_build('sensor-emulator', '.', dockerfile='src/Industrial.Sensor.Emulator/Dockerfile')
docker_build('web-api', '.', dockerfile='src/Industrial.Web.Api/Dockerfile')

# Development uses node:24, production uses my dockerfile
# Dashboard only needs the package.json for the build context
# docker_build('web-dashboard', 'src/Industrial.Web.Dashboard', dockerfile='src/Industrial.Web.Dashboard/Dockerfile')

# Spin up Postgres and Kafka
docker_compose('docker-compose.yaml')

# Tilt starts dependents as soon as a container starts and ignores Compose's depends_on
# conditions, so Postgres could start before its certificates existed. Wait on each condition.
compose = decode_yaml(local('docker compose config', quiet=True))
waits = {}
for name, service in compose['services'].items():
    deps = []
    for dep, rule in (service.get('depends_on') or {}).items():
        wait = 'wait-' + dep
        if wait not in waits:
            waits[wait] = rule['condition']
            local_resource(
                wait,
                cmd=['./scripts/wait-for-service.sh', dep, rule['condition']],
                resource_deps=[dep],
                allow_parallel=True,
                labels=['startup-checks'],
            )
        elif waits[wait] != rule['condition']:
            fail('%s is waited on with two different conditions' % dep)
        deps.append(wait)
    if deps:
        dc_resource(name, resource_deps=deps)
