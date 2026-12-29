import Foundation

#if canImport(ActivityKit)
import ActivityKit
#endif

#if canImport(UIKit)
import UIKit
#endif

// The app-side half of the Dynamic Island bridge.
//
// ActivityKit has no C or Objective-C entry point, so this has to be Swift. The C# side
// (DynamicIslandReporter.cs) atomically writes user://island_state.json ONLY when run state
// actually changes; this poller reads it every 0.5 s and starts/updates/ends the Live Activity.
//
// Live Activities exist specifically to remain visible when the user backgrounds the app or locks
// the phone, so we DO NOT end the activity on didEnterBackground. Instead we attach a staleDate
// (30 minutes) so abandoned activities after a force-quit are marked stale by iOS, end cleanly on
// applicationWillTerminate with a background task, and end any orphaned previous-session activity
// on cold start when no run is active.

private let islandForegroundTickSeconds: Double = 2.0
private let islandStateFileName = "island_state.json"
private let islandStatusFileName = "island_status.txt"
private let islandStatusLimit = 8000
private let islandAvatarLimit = 3 * 1024
private let islandStaleWindowSeconds: TimeInterval = 30 * 60

private final class Sts2IslandPoller: @unchecked Sendable {
	static let shared = Sts2IslandPoller()

	private let queue = DispatchQueue(label: "com.placeholder.sts2.island.poll")
	private let logQueue = DispatchQueue(label: "com.placeholder.sts2.island.log")
	private static let isoFormatter = ISO8601DateFormatter()
	private var timer: DispatchSourceTimer?
	private var started = false
	private var resolvedUserDir: URL?
	private var lastResolvedAt: Date = .distantPast
	private var lastPayloadData: Data?
	private var loggedDisabledOnce = false
	private var avatarCache: (name: String, stamp: String, data: Data?) = ("", "", nil)
	private var pendingOperation: Task<Void, Never>?

	func start() {
		queue.async { [self] in
			guard !started else { return }
			started = true
			_ = userDir()
			let source = DispatchSource.makeTimerSource(queue: queue)
			source.schedule(deadline: .now() + 2.0, repeating: islandForegroundTickSeconds, leeway: .milliseconds(250))
			source.setEventHandler { [weak self] in self?.tick() }
			source.resume()
			timer = source
			#if canImport(UIKit)
			// Sync immediately whenever the app resigns active so the Dynamic Island / Lock Screen
			// reflects the exact latest HP/floor the instant the player swipes home or locks the phone.
			NotificationCenter.default.addObserver(
				forName: UIApplication.willResignActiveNotification,
				object: nil,
				queue: nil) { [weak self] _ in
					self?.queue.async { [weak self] in
						self?.tick()
					}
				}
			// Only terminate the Live Activity when the app is actually terminating, not when it
			// moves to the background (which is when the user sees the Dynamic Island / Lock Screen).
			NotificationCenter.default.addObserver(
				forName: UIApplication.willTerminateNotification,
				object: nil,
				queue: nil) { [weak self] _ in
					guard let self else { return }
					let bgTask = UIApplication.shared.beginBackgroundTask(withName: "EndSts2Island", expirationHandler: nil)
					self.queue.async { [self] in
						self.status("app terminating, ending the activity")
						if #available(iOS 16.1, *) {
							self.enqueueActivityWork { [self] in
								await self.endAllActivitiesNow()
								if bgTask != .invalid {
									DispatchQueue.main.async {
										UIApplication.shared.endBackgroundTask(bgTask)
									}
								}
							}
						} else if bgTask != .invalid {
							DispatchQueue.main.async {
								UIApplication.shared.endBackgroundTask(bgTask)
							}
						}
					}
				}
			#endif
			status("poller started")
		}
	}

	// MARK: - One tick

	private func tick() {
		guard let dir = userDir() else { return }
		let stateURL = dir.appendingPathComponent(islandStateFileName)
		guard let data = try? Data(contentsOf: stateURL) else {
			return
		}
		if let last = lastPayloadData, last == data {
			return
		}
		guard let snapshot = Snapshot(data: data) else {
			status("ignored unparsable state (\(data.count) bytes)")
			return
		}
		lastPayloadData = data
		if #available(iOS 16.1, *) {
			apply(snapshot, dir: dir)
		}
	}

	// MARK: - Live Activity

	@available(iOS 16.1, *)
	private func enqueueActivityWork(_ work: @escaping @Sendable () async -> Void) {
		let previous = pendingOperation
		pendingOperation = Task {
			await previous?.value
			await work()
		}
	}

	@available(iOS 16.1, *)
	private func apply(_ snapshot: Snapshot, dir: URL) {
		let info = ActivityAuthorizationInfo()
		guard info.areActivitiesEnabled else {
			if !loggedDisabledOnce {
				loggedDisabledOnce = true
				status("live activities are disabled in Settings")
			}
			return
		}
		loggedDisabledOnce = false

		guard snapshot.active else {
			endActivity()
			return
		}

		let avatar = avatarData(dir: dir, named: snapshot.avatar)
		let avatarStamp = avatarCache.stamp
		let runId = "run-\(snapshot.act)-\(snapshot.character)"
		let nextState = makeState(snapshot, avatar: avatar)

		enqueueActivityWork { [self] in
			if let existing = Activity<Sts2RunActivityAttributes>.activities.first {
				if existing.attributes.runId == runId {
					await Self.updateActivity(existing, state: nextState)
					return
				}
				// Switched character or act: replace the activity cleanly so attributes stay accurate.
				self.status("run changed \(existing.attributes.runId) -> \(runId), replacing activity")
				await self.endAllActivitiesNow()
			}
			self.requestActivity(runId: runId, snapshot: snapshot, avatar: avatar, avatarStamp: avatarStamp)
		}
	}

	@available(iOS 16.1, *)
	private static func updateActivity(_ activity: Activity<Sts2RunActivityAttributes>, state: Sts2RunActivityAttributes.ContentState) async {
		let staleAt = Date().addingTimeInterval(islandStaleWindowSeconds)
		if #available(iOS 16.2, *) {
			await activity.update(ActivityContent(state: state, staleDate: staleAt))
		} else {
			await activity.update(using: state)
		}
	}

	@available(iOS 16.1, *)
	private func requestActivity(runId: String, snapshot: Snapshot, avatar: Data?, avatarStamp: String) {
		status("requesting activity hp=\(snapshot.hp)/\(snapshot.maxHp) floor=\(snapshot.floor) avatar=\(avatar?.count ?? 0)B")
		let staleAt = Date().addingTimeInterval(islandStaleWindowSeconds)
		let attempts: [Data?] = avatar != nil ? [avatar, nil] : [nil]
		for attempt in attempts {
			do {
				let state = makeState(snapshot, avatar: attempt)
				if #available(iOS 16.2, *) {
					_ = try Activity<Sts2RunActivityAttributes>.request(
						attributes: Sts2RunActivityAttributes(runId: runId),
						content: ActivityContent(state: state, staleDate: staleAt),
						pushType: nil)
				} else {
					_ = try Activity<Sts2RunActivityAttributes>.request(
						attributes: Sts2RunActivityAttributes(runId: runId),
						contentState: state,
						pushType: nil)
				}
				status("activity started \(runId)\(attempt == nil ? " (no avatar)" : "")")
				if attempt == nil && avatar != nil {
					// Only suppress avatar for this specific failed payload size/content, not on
					// transient errors where both attempts failed.
					queue.async { [self] in
						if self.avatarCache.name == snapshot.avatar && self.avatarCache.stamp == avatarStamp {
							self.avatarCache = (snapshot.avatar, avatarStamp, nil)
						}
					}
				}
				return
			} catch {
				status("request failed\(attempt == nil ? " without avatar" : ""): \(error.localizedDescription)")
			}
		}
	}

	@available(iOS 16.1, *)
	private func makeState(_ snapshot: Snapshot, avatar: Data?) -> Sts2RunActivityAttributes.ContentState {
		Sts2RunActivityAttributes.ContentState(
			hp: snapshot.hp,
			maxHp: snapshot.maxHp,
			floor: snapshot.floor,
			act: snapshot.act,
			gold: snapshot.gold,
			character: snapshot.character,
			avatar: avatar)
	}

	@available(iOS 16.1, *)
	private func endActivity() {
		enqueueActivityWork { [self] in
			let activities = Activity<Sts2RunActivityAttributes>.activities
			guard !activities.isEmpty else { return }
			await self.endAllActivitiesNow()
			self.status("activity ended")
		}
	}

	@available(iOS 16.1, *)
	private func endAllActivitiesNow() async {
		let activities = Activity<Sts2RunActivityAttributes>.activities
		for activity in activities {
			if #available(iOS 16.2, *) {
				await activity.end(ActivityContent(state: activity.content.state, staleDate: nil), dismissalPolicy: .immediate)
			} else {
				await activity.end(using: activity.contentState, dismissalPolicy: .immediate)
			}
		}
	}

	// MARK: - The portrait

	private func avatarData(dir: URL, named name: String) -> Data? {
		guard !name.isEmpty else { return nil }
		let url = dir.appendingPathComponent(name)
		let stamp = fileStamp(url)
		if stamp.isEmpty {
			if avatarCache.name != name || avatarCache.data != nil {
				status("avatar '\(name)' is missing next to the state file")
			}
			avatarCache = (name, "", nil)
			return nil
		}
		if avatarCache.name == name, avatarCache.stamp == stamp {
			return avatarCache.data
		}
		guard let data = try? Data(contentsOf: url) else {
			avatarCache = (name, stamp, nil)
			return nil
		}
		guard data.count <= islandAvatarLimit else {
			status("avatar '\(name)' is \(data.count) bytes, over the \(islandAvatarLimit) limit")
			avatarCache = (name, stamp, nil)
			return nil
		}
		avatarCache = (name, stamp, data)
		status("avatar '\(name)' loaded (\(data.count) bytes)")
		return data
	}

	private func fileStamp(_ url: URL) -> String {
		guard let attributes = try? FileManager.default.attributesOfItem(atPath: url.path) else {
			return ""
		}
		let size = (attributes[.size] as? NSNumber)?.intValue ?? 0
		let modifiedMs = Int64(((attributes[.modificationDate] as? Date)?.timeIntervalSince1970 ?? 0) * 1000.0)
		return "\(size)-\(modifiedMs)"
	}

	// MARK: - Where the reporter writes

	private func userDir() -> URL? {
		if let cached = resolvedUserDir, (try? cached.checkResourceIsReachable()) == true {
			let stateFile = cached.appendingPathComponent(islandStateFileName)
			if FileManager.default.fileExists(atPath: stateFile.path) {
				return cached
			}
			if Date().timeIntervalSince(lastResolvedAt) < 30 {
				return cached
			}
		}
		let fm = FileManager.default
		var candidateRoots: [URL] = []
		if let documents = fm.urls(for: .documentDirectory, in: .userDomainMask).first {
			candidateRoots.append(documents)
		}
		if let appSupport = fm.urls(for: .applicationSupportDirectory, in: .userDomainMask).first {
			candidateRoots.append(appSupport.appendingPathComponent("Godot/app_userdata", isDirectory: true))
			candidateRoots.append(appSupport)
		}
		if let caches = fm.urls(for: .cachesDirectory, in: .userDomainMask).first {
			candidateRoots.append(caches)
		}
		for root in candidateRoots {
			if let direct = stateFileIn(root) {
				resolvedUserDir = direct
				lastResolvedAt = Date()
				status("state directory resolved to \(direct.path)")
				return direct
			}
			guard let entries = try? fm.contentsOfDirectory(at: root, includingPropertiesForKeys: [.isDirectoryKey], options: [.skipsHiddenFiles]) else {
				continue
			}
			for entry in entries {
				if let found = stateFileIn(entry) {
					resolvedUserDir = found
					lastResolvedAt = Date()
					status("state directory resolved to \(found.path)")
					return found
				}
			}
		}
		if let first = candidateRoots.first {
			resolvedUserDir = first
			lastResolvedAt = Date()
			return first
		}
		resolvedUserDir = nil
		lastResolvedAt = Date()
		return nil
	}

	private func stateFileIn(_ dir: URL) -> URL? {
		let stateFile = dir.appendingPathComponent(islandStateFileName)
		let fm = FileManager.default
		if fm.fileExists(atPath: stateFile.path) {
			return dir
		}
		if fm.fileExists(atPath: dir.appendingPathComponent("logs").path) {
			return dir
		}
		return nil
	}

	// MARK: - Diagnostics

	private func status(_ line: String) {
		let dir = resolvedUserDir
		logQueue.async {
			guard let dir else { return }
			let url = dir.appendingPathComponent(islandStatusFileName)
			let stamp = Self.isoFormatter.string(from: Date())
			let entry = "[\(stamp)] \(line)\n"
			let fm = FileManager.default
			if let attrs = try? fm.attributesOfItem(atPath: url.path),
			   let size = (attrs[.size] as? NSNumber)?.intValue,
			   size > 0 && size + entry.utf8.count <= islandStatusLimit,
			   let handle = try? FileHandle(forWritingTo: url) {
				defer { try? handle.close() }
				_ = try? handle.seekToEnd()
				if let entryData = entry.data(using: .utf8) {
					try? handle.write(contentsOf: entryData)
					return
				}
			}
			var existing = (try? String(contentsOf: url, encoding: .utf8)) ?? ""
			if existing.count > islandStatusLimit {
				existing = String(existing.suffix(islandStatusLimit / 2))
			}
			existing += entry
			try? existing.write(to: url, atomically: true, encoding: .utf8)
		}
	}

	// MARK: - State payload

	private struct Snapshot {
		let active: Bool
		let hp: Int
		let maxHp: Int
		let floor: Int
		let act: Int
		let gold: Int
		let character: String
		let avatar: String

		init?(data: Data) {
			guard let object = try? JSONSerialization.jsonObject(with: data),
			      let dict = object as? [String: Any] else { return nil }
			active = (dict["active"] as? Bool) ?? false
			hp = (dict["hp"] as? Int) ?? 0
			maxHp = (dict["maxHp"] as? Int) ?? 0
			floor = (dict["floor"] as? Int) ?? 0
			act = (dict["act"] as? Int) ?? 1
			gold = (dict["gold"] as? Int) ?? 0
			character = (dict["character"] as? String) ?? ""
			avatar = (dict["avatar"] as? String) ?? ""
		}
	}
}

@_cdecl("sts2_island_bootstrap")
public func sts2_island_bootstrap() {
	Sts2IslandPoller.shared.start()
}
