CREATE TABLE `fm_coach_memory` (
	`save_id` text NOT NULL,
	`key` text NOT NULL,
	`kind` text NOT NULL,
	`choice` text NOT NULL,
	`game_date` text NOT NULL,
	`context` text NOT NULL,
	`reviewed_at` text,
	`outcome` text,
	`decided_at` text NOT NULL,
	PRIMARY KEY(`save_id`, `key`),
	FOREIGN KEY (`save_id`) REFERENCES `saves`(`id`) ON UPDATE no action ON DELETE cascade
);
