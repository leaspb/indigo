import {
  HubConnection,
  HubConnectionBuilder,
  LogLevel,
} from '@microsoft/signalr'

let connection: HubConnection | null = null

export function getConnection(): HubConnection {
  if (connection) {
    return connection
  }

  connection = new HubConnectionBuilder()
    .withUrl('/hub')
    .withAutomaticReconnect()
    .configureLogging(LogLevel.Warning)
    .build()

  return connection
}
